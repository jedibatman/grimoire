import { describe, expect, it } from 'vitest'

import { deltaSign, deltaWord, missingPricing, movementDetail, positionDetail, pricingCaption } from './presentation'
import { movement, snapshot } from './testing/fixtures'

describe('analytics presentation', () => {
  it.each([
    ['2.85', 'gain'],
    ['0.01', 'gain'],
    ['12345678901234567890.10', 'gain'],
    ['-0.51', 'loss'],
    ['-0.0000000000000000000000000001', 'loss'],
    ['0', 'none'],
    ['0.00', 'none'],
    ['-0.00', 'none'],
    [' 1.00 ', 'gain'],
  ] as const)('reads the sign of %j as %s, as text', (raw, sign) => {
    expect(deltaSign(raw)).toBe(sign)
  })

  it('names each sign in words', () => {
    expect([deltaWord('gain'), deltaWord('loss'), deltaWord('none')]).toEqual(['increase', 'decrease', 'no change'])
  })

  it('labels a position by printing, finish, and condition, with a dash for no printing', () => {
    expect(positionDetail({ setCode: 'TLE', collectorNumber: '32', finish: 'foil', condition: 'near_mint' })).toBe(
      'TLE • 32 • Foil • Near Mint',
    )
    expect(positionDetail({ setCode: null, collectorNumber: ' ', finish: 'unknown', condition: 'light_played' })).toBe(
      '— • Unknown • Light Played',
    )
    // A token the page does not know is shown as sent.
    expect(positionDetail({ setCode: 'BS', collectorNumber: null, finish: 'galaxy', condition: 'graded' })).toBe(
      'BS • galaxy • graded',
    )
  })

  it('adds the compared snapshot to a movement detail', () => {
    expect(movementDetail(movement({ previousSnapshotDateDisplay: '24/11/2026' }))).toBe(
      'TLE • 32 • Foil • Near Mint • Compared to 24/11/2026',
    )
  })

  it('falls back to the missing-pricing caption when a refresh time is absent', () => {
    expect(pricingCaption({ status: 'fresh', refreshedAt: null, refreshedAtDisplay: null })).toBe(
      'No successful pricing refresh has completed yet.',
    )
    expect(pricingCaption({ status: 'unknown', refreshedAt: '2026-11-25T06:00:00Z', refreshedAtDisplay: 'today' })).toBe(
      'No successful pricing refresh has completed yet.',
    )
  })

  it('counts missing pricing as missing finishes plus missing prices', () => {
    expect(missingPricing(snapshot({ missingFinishGroups: 2, missingPriceGroups: 3 }))).toBe(5)
  })
})
