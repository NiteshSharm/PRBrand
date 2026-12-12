import type { Page } from '@playwright/test'

export interface BrowserAcquisitionTask {
  goal: string
  allowedOrigin: string
  cardSelector: string
  linkSelector: string
  maxScrolls: number
  maxItems: number
  maxMilliseconds: number
}

export interface BrowserCandidate {
  url: string
  title: string
  excerpt: string
  excerptSha256: string
  capturedAt: string
  matchedTerms: string[]
}

export interface BrowserAcquisitionResult {
  candidates: BrowserCandidate[]
  scrolls: number
  status: 'unverified-candidates'
}

export function acquireBrowserCandidates(
  page: Page,
  task: BrowserAcquisitionTask,
  options?: {
    authorizeAction?: (action: {
      operation: 'read' | 'scroll' | 'return'
      url: string
    }) => Promise<boolean>
    signal?: AbortSignal
  },
): Promise<BrowserAcquisitionResult>
