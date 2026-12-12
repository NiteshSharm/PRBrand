import { expect, test } from '@playwright/test'
import { acquireBrowserCandidates } from '../companion/browser-acquisition.mjs'

const origin = 'http://127.0.0.1:5173'
const task = {
  goal: 'Find energy infrastructure investors',
  allowedOrigin: origin,
  cardSelector: '.result-card',
  linkSelector: 'a',
  maxScrolls: 2,
  maxItems: 5,
  maxMilliseconds: 5_000,
}

test.beforeEach(async ({ page }) => {
  await page.route(`${origin}/browser-fixture`, (route) =>
    route.fulfill({
      contentType: 'text/html',
      body: `
    <article class="result-card">North Energy Capital<br>Invests in energy infrastructure
      <a href="${origin}/in/north-energy">Profile</a></article>
    <article class="result-card">Art gallery<br>New exhibitions
      <a href="${origin}/in/art">Profile</a></article>
    <div style="height: 2000px"></div>
    <script>
      let loaded = false;
      window.addEventListener('scroll', () => {
        if (loaded || window.scrollY < 100) return;
        loaded = true;
        const card = document.createElement('article');
        card.className = 'result-card';
        card.innerHTML = 'Green Infrastructure Fund<br>Energy project investor <a href="/in/green-fund">Profile</a>';
        document.body.append(card);
      });
    </script>
  `,
    }),
  )
  await page.goto(`${origin}/browser-fixture`)
})

test('scrolls a bounded feed and returns reviewable goal-relevant candidates', async ({ page }) => {
  const operations: string[] = []
  const result = await acquireBrowserCandidates(page, task, {
    authorizeAction: async ({ operation }: { operation: string }) => {
      operations.push(operation)
      return true
    },
  })

  expect(result.scrolls).toBe(2)
  expect(result.status).toBe('unverified-candidates')
  expect(result.candidates.map((candidate: { url: string }) => candidate.url).sort()).toEqual([
    `${origin}/in/green-fund`,
    `${origin}/in/north-energy`,
  ])
  const north = result.candidates.find(
    (candidate: { url: string }) => candidate.url === `${origin}/in/north-energy`,
  )
  expect(north?.excerpt).toContain('Invests in energy infrastructure')
  expect(north?.excerptSha256).toMatch(/^[a-f0-9]{64}$/)
  expect(operations).toContain('scroll')
  expect(operations.at(-1)).toBe('return')
})

test('refuses browser work when authority is missing or revoked', async ({ page }) => {
  await expect(acquireBrowserCandidates(page, task)).rejects.toThrow('authority check')
  await expect(
    acquireBrowserCandidates(page, task, { authorizeAction: async () => false }),
  ).rejects.toThrow('authority was revoked')
})

test('stops when navigation leaves the approved origin', async ({ page }) => {
  await page.goto('about:blank')
  await expect(
    acquireBrowserCandidates(page, task, { authorizeAction: async () => true }),
  ).rejects.toThrow('approved origin')
})

test('cancellation during authorization prevents the next scroll', async ({ page }) => {
  const controller = new AbortController()
  await expect(
    acquireBrowserCandidates(page, task, {
      signal: controller.signal,
      authorizeAction: async ({ operation }: { operation: string }) => {
        if (operation === 'scroll') controller.abort()
        return true
      },
    }),
  ).rejects.toThrow('cancelled')
  expect(await page.evaluate(() => window.scrollY)).toBe(0)
})
