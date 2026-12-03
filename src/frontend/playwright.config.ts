// Release-mode browser tests for the app. Run with `pnpm run e2e:release`, which stages the release
// first; e2e/support/global-setup.ts builds and tears down the disposable stack.
import { join, resolve } from 'node:path'

import { defineConfig } from '@playwright/test'

const outputRoot = join(resolve(import.meta.dirname, '..', '..'), '.tmp', 'e2e')
const externalMode = Boolean(process.env['GRIMOIRE_E2E_BASE_URL'])

export default defineConfig({
  testDir: './e2e',
  testMatch: /\.e2e\.ts$/,
  // External mode targets a running stack whose catalog is not ready; only those specs apply.
  ...(externalMode ? { grep: /@not_ready/ } : {}),
  globalSetup: './e2e/support/global-setup.ts',
  outputDir: join(outputRoot, 'test-results'),
  // results.json feeds the validate run history (scripts/stack/validate-history.mjs).
  reporter: [
    ['list'],
    ['html', { outputFolder: join(outputRoot, 'report'), open: 'never' }],
    ['json', { outputFile: join(outputRoot, 'results.json') }],
  ],
  forbidOnly: Boolean(process.env['CI']),
  // Files run in parallel, each file's tests in order in one worker. Tests that share a known
  // account or a singleton job take a cross-worker lock (`withLock` in e2e/support/fixtures.ts).
  // CI runners also host the nine servers on fewer cores; external mode is one stack this
  // harness cannot reconfigure, so it stays on one worker.
  fullyParallel: false,
  workers: externalMode ? 1 : process.env['CI'] ? 2 : 4,
  retries: 0,
  timeout: 30_000,
  expect: { timeout: 10_000 },
  use: {
    browserName: 'chromium',
    // Failures keep a screenshot and an error-context snapshot. Tracing stays off: with
    // Playwright 1.58.2, finalizing a trace for a page served by Kestrel stalls the worker
    // until the test timeout, turning every failure into a 30-second hang.
    trace: 'off',
    screenshot: 'only-on-failure',
  },
  projects: [
    {
      name: 'mobile-390',
      use: { viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true },
    },
    {
      name: 'desktop-1440',
      use: { viewport: { width: 1440, height: 900 } },
    },
  ],
})
