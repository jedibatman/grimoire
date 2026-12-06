import { describe, expect, it } from 'vitest'

import { dateLabel, formatLabel } from './deckLabels'

describe('deck labels', () => {
  it('capitalizes a format token and spaces its underscores', () => {
    expect(formatLabel('commander')).toBe('Commander')
    expect(formatLabel('pauper_commander')).toBe('Pauper commander')
    expect(formatLabel('')).toBe('')
  })

  it('writes a date in UTC, whatever the zone of the browser, and nothing for a bad date', () => {
    expect(dateLabel('2026-11-21T02:30:00Z')).toBe('Nov 21, 2026')
    expect(dateLabel('2026-11-21T23:59:59-05:00')).toBe('Nov 22, 2026')
    expect(dateLabel('not a date')).toBe('')
  })
})
