import { afterEach } from 'vitest'

// Notices are module state that outlives a view, so one left showing would leak into the next
// test. Clearing here covers every test file, including ones added later.
//
// The module is imported inside the hook, not at the top: a setup file runs before the test file,
// and a module loaded here would bind the real announcer before a test's `vi.mock` of it applies.
// A test that calls `vi.resetModules()` (features/admin/presentation.test.ts) gets a new instance
// of the module afterwards, and this hook then clears whichever instance the import resolves to,
// which may not be the one the test's views used.
afterEach(async () => {
  const { clearNotices } = await import('@/shared/notices')
  clearNotices()
})
