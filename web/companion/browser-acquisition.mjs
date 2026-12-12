import { createHash } from 'node:crypto'

const goalWords = (value) =>
  new Set(
    value
      .toLowerCase()
      .match(/[\p{L}\p{N}]{3,}/gu)
      ?.filter(
        (word) =>
          !new Set(['the', 'and', 'for', 'with', 'from', 'that', 'this', 'want', 'find']).has(word),
      ) ?? [],
  )

const boundedInteger = (value, name, maximum) => {
  if (!Number.isInteger(value) || value < 1 || value > maximum) {
    throw new Error(`${name} must be between 1 and ${maximum}.`)
  }
  return value
}

const validateTask = (task) => {
  if (typeof task?.goal !== 'string' || task.goal.trim().length < 10 || task.goal.length > 500) {
    throw new Error('A goal between 10 and 500 characters is required.')
  }
  const origin = new URL(task.allowedOrigin)
  if (
    origin.origin !== task.allowedOrigin ||
    (origin.protocol !== 'https:' &&
      !(origin.protocol === 'http:' && ['localhost', '127.0.0.1'].includes(origin.hostname)))
  ) {
    throw new Error('The task needs one HTTPS origin, or a loopback origin for local tests.')
  }
  if (typeof task.cardSelector !== 'string' || !task.cardSelector.trim()) {
    throw new Error('A card selector is required.')
  }
  if (typeof task.linkSelector !== 'string' || !task.linkSelector.trim()) {
    throw new Error('A link selector is required.')
  }
  return {
    ...task,
    maxScrolls: boundedInteger(task.maxScrolls, 'maxScrolls', 20),
    maxItems: boundedInteger(task.maxItems, 'maxItems', 50),
    maxMilliseconds: boundedInteger(task.maxMilliseconds, 'maxMilliseconds', 60_000),
  }
}

/**
 * Read-only acquisition for a separately authorized browser task. The caller
 * supplies the server authority check; this module never owns credentials,
 * persists candidates, or treats a candidate as accepted evidence.
 */
export async function acquireBrowserCandidates(page, taskInput, { authorizeAction, signal } = {}) {
  const task = validateTask(taskInput)
  if (typeof authorizeAction !== 'function') {
    throw new Error('An authority check is required before browser work.')
  }
  const deadline = Date.now() + task.maxMilliseconds
  const terms = goalWords(task.goal)
  const found = new Map()
  let scrolls = 0

  const check = async (operation) => {
    if (signal?.aborted) throw new Error('Browser task cancelled.')
    if (Date.now() >= deadline) throw new Error('Browser task deadline expired.')
    if (new URL(page.url()).origin !== task.allowedOrigin) {
      throw new Error('Browser left the approved origin.')
    }
    const authorized = await authorizeAction({ operation, url: page.url() })
    if (signal?.aborted) throw new Error('Browser task cancelled.')
    if (Date.now() >= deadline) throw new Error('Browser task deadline expired.')
    if (new URL(page.url()).origin !== task.allowedOrigin) {
      throw new Error('Browser left the approved origin.')
    }
    if (authorized !== true) {
      throw new Error('Browser task authority was revoked.')
    }
  }

  for (let step = 0; step <= task.maxScrolls; step += 1) {
    await check('read')
    const cards = await page.evaluate(
      ({ cardSelector, linkSelector }) =>
        Array.from(document.querySelectorAll(cardSelector))
          .filter((card) => card.getClientRects().length > 0)
          .slice(0, 100)
          .map((card) => ({
            text: (card.innerText ?? '').trim().slice(0, 1_000),
            url: card.querySelector(linkSelector)?.href ?? '',
          })),
      { cardSelector: task.cardSelector, linkSelector: task.linkSelector },
    )
    await check('read')
    for (const card of cards) {
      let url
      try {
        url = new URL(card.url)
      } catch {
        continue
      }
      if (url.origin !== task.allowedOrigin || !card.text || found.has(url.href)) continue
      const cardTerms = goalWords(card.text)
      const matchedTerms = [...terms].filter((term) => cardTerms.has(term))
      if (matchedTerms.length === 0) continue
      found.set(url.href, {
        url: url.href,
        title: card.text.split('\n')[0].slice(0, 160),
        excerpt: card.text,
        excerptSha256: createHash('sha256').update(card.text).digest('hex'),
        capturedAt: new Date().toISOString(),
        matchedTerms,
      })
      if (found.size >= task.maxItems) break
    }
    if (found.size >= task.maxItems || step === task.maxScrolls) break
    await check('scroll')
    await page.evaluate(() => window.scrollBy(0, Math.max(window.innerHeight, 500)))
    scrolls += 1
    await page.waitForTimeout(100)
  }
  await check('return')
  return {
    candidates: [...found.values()].sort(
      (a, b) => b.matchedTerms.length - a.matchedTerms.length || a.url.localeCompare(b.url),
    ),
    scrolls,
    status: 'unverified-candidates',
  }
}
