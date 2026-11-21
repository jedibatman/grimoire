import { afterEach, describe, expect, it, vi } from 'vitest'

import { jobSummary } from '@/app/adminFixtures'

import { actionIneligibleCopy, failureDetailCopy, truncate } from './presentation'

afterEach(() => {
  vi.unstubAllGlobals()
  vi.resetModules()
})

describe('truncate', () => {
  it('keeps text at or under the limit, trimmed', () => {
    expect(truncate('  short  ', 140)).toBe('short')
    expect(truncate('a'.repeat(140), 140)).toBe('a'.repeat(140))
  })

  it('counts and cuts by user-perceived characters, as Phoenix String.slice does', () => {
    // Each family emoji is one grapheme of seven code points (eleven UTF-16 code units).
    const family = '👨‍👩‍👧‍👦'
    expect(truncate(family.repeat(5), 5)).toBe(family.repeat(5))
    expect(truncate(family.repeat(6), 5)).toBe(`${family.repeat(4)}…`)
    // A cut that lands just after a surrogate-pair emoji keeps it whole.
    expect(truncate(`ab😀${'c'.repeat(10)}`, 4)).toBe('ab😀…')
    // A combining accent stays with its letter.
    expect(truncate('ééé', 2)).toBe('é…')
  })

  it('falls back to code points without Intl.Segmenter, never splitting a surrogate pair', async () => {
    vi.stubGlobal('Intl', { ...Intl, Segmenter: undefined })
    vi.resetModules()
    const fallback = await import('./presentation')
    expect(fallback.truncate('😀😀😀😀', 3)).toBe('😀😀…')
    expect(fallback.truncate(`ab😀${'c'.repeat(10)}`, 4)).toBe('ab😀…')
  })

  it('limits a failure detail error to 140 characters', () => {
    const copy = failureDetailCopy(jobSummary({ lastError: '😀'.repeat(200) }))
    expect(copy).toContain(`${'😀'.repeat(139)}…`)
    expect(copy).not.toContain('😀'.repeat(140))
  })
})

describe('actionIneligibleCopy', () => {
  it('names the current state when the answer carried the job', () => {
    expect(actionIneligibleCopy('cancel', jobSummary({ state: 'cancelled', stateLabel: 'Cancelled' }), 12)).toBe(
      'Cancel is only available for queued or scheduled jobs. Seed refresh job #12 is currently cancelled.',
    )
  })

  it('says the action did not apply because the state changed when it did not', () => {
    expect(actionIneligibleCopy('retry', null, 30)).toBe('Retry did not apply to job #30; its state changed.')
    expect(actionIneligibleCopy('cancel', null, '12')).toBe('Cancel did not apply to job #12; its state changed.')
  })
})
