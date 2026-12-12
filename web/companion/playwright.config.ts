import { defineConfig, devices } from '@playwright/test'

export default defineConfig({
  testDir: '../e2e',
  testMatch: 'browser-acquisition.spec.ts',
  workers: 1,
  retries: 0,
  reporter: 'list',
  timeout: 30_000,
  use: { ...devices['Desktop Chrome'] },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
})
