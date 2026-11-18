import { describe, expect, it } from 'vitest'

import { grouped, print } from '@/app/catalogFixtures'

import {
  allPrints,
  compareDisplayOrder,
  featuredPrint,
  hasReleasedGameplayPrint,
  oracleDisplayPrint,
  setPrintCounts,
  utcToday,
  variationRootId,
} from './prints'

const today = '2026-11-18'

function ids(prints: { id: string }[]): string[] {
  return prints.map((item) => item.id)
}

describe('print display order', () => {
  it('orders ordinary before special, standard family first, released before unreleased, newest first', () => {
    const prints = [
      print({ id: 'special', is_special_print: true, released_at: '2020-01-01' }),
      print({ id: 'off-family', is_standard_family_print: false, released_at: '2024-01-01' }),
      print({ id: 'future', released_at: '2027-01-01' }),
      print({ id: 'undated', released_at: null }),
      print({ id: 'old', released_at: '1993-08-05' }),
      print({ id: 'new', released_at: '2021-06-18' }),
    ]

    const sorted = [...prints].sort((left, right) => compareDisplayOrder(left, right, today))

    expect(ids(sorted)).toEqual(['new', 'old', 'future', 'undated', 'off-family', 'special'])
  })

  it('breaks ties by root code, set, natural collector number, then lowercased id', () => {
    const base = { released_at: '2021-01-01' }
    const prints = [
      print({ ...base, id: 'B', set_code: 'abc', collector_number: '10' }),
      print({ ...base, id: 'a', set_code: 'abc', collector_number: '10' }),
      print({ ...base, id: 'c', set_code: 'abc', collector_number: '9' }),
      print({ ...base, id: 'd', set_code: 'abc', collector_number: '9a' }),
      print({ ...base, id: 'e', set_code: 'abc', collector_number: '123456789012345678901234567890' }),
      print({ ...base, id: 'f', set_code: 'abb', collector_number: '500' }),
      print({ ...base, id: 'g', set_code: 'zzz', standard_release_root_code: null, collector_number: '1' }),
    ]

    const sorted = [...prints].sort((left, right) => compareDisplayOrder(left, right, today))

    // A null root sorts as the empty string, ahead of any code.
    expect(ids(sorted)).toEqual(['g', 'f', 'c', 'd', 'a', 'B', 'e'])
  })

  it('treats a release date of today as released', () => {
    const sorted = [print({ id: 'later', released_at: '2026-11-19' }), print({ id: 'today', released_at: today })].sort(
      (left, right) => compareDisplayOrder(left, right, today),
    )
    expect(ids(sorted)).toEqual(['today', 'later'])
  })

  it('formats today in UTC', () => {
    expect(utcToday(new Date('2026-11-18T23:59:59-05:00'))).toBe('2026-11-19')
  })
})

describe('print choice', () => {
  const lea = print({ id: 'lea', set_code: 'lea', rarity: 'common', released_at: '1993-08-05' })
  const m10 = print({ id: 'm10', set_code: 'm10', rarity: 'common', released_at: '2009-07-17' })
  const m10Variant = print({
    id: 'm10-variant',
    set_code: 'm10',
    rarity: 'rare',
    released_at: '2009-07-17',
    is_variation: true,
    variation_of_print_id: 'm10',
  })
  const promo = print({ id: 'promo', set_code: 'pmei', rarity: 'rare', is_special_print: true })
  const prints = grouped([{ base: lea }, { base: m10, variations: [m10Variant] }], [promo], 'lea')

  it('finds the family root of a variation', () => {
    expect(variationRootId(m10Variant)).toBe('m10')
    expect(variationRootId({ id: 'x', variation_root_print_id: 'root', variation_of_print_id: 'm10' })).toBe('root')
    expect(variationRootId(lea)).toBe('lea')
  })

  it('lists every print: family bases and variations, then special prints', () => {
    expect(ids(allPrints(prints))).toEqual(['lea', 'm10', 'm10-variant', 'promo'])
  })

  it('features the stored print, else the first family base, else the first special print', () => {
    expect(featuredPrint(prints, 'm10')?.id).toBe('m10')
    expect(featuredPrint(prints, 'promo')?.id).toBe('promo')
    // A variation is never featured directly.
    expect(featuredPrint(prints, 'm10-variant')?.id).toBe('lea')
    expect(featuredPrint(grouped([], [promo], null), null)?.id).toBe('promo')
    expect(featuredPrint(grouped([], [], null), null)).toBeNull()
  })

  it('uses the featured print when there are no set or rarity filters', () => {
    expect(oracleDisplayPrint(prints, 'lea', { sets: [], rarities: [] }, today)?.id).toBe('lea')
  })

  it('picks the first matching family representative for set and rarity filters, case-insensitively', () => {
    expect(oracleDisplayPrint(prints, 'lea', { sets: ['M10'], rarities: [] }, today)?.id).toBe('m10')
    // Only the variant is rare in M10, so the family is represented by it.
    expect(oracleDisplayPrint(prints, 'lea', { sets: ['m10'], rarities: ['RARE'] }, today)?.id).toBe('m10-variant')
    // The newest matching family wins; the special promo sorts after ordinary prints.
    expect(oracleDisplayPrint(prints, 'lea', { sets: [], rarities: ['rare'] }, today)?.id).toBe('m10-variant')
    expect(oracleDisplayPrint(prints, 'lea', { sets: ['pmei'], rarities: [] }, today)?.id).toBe('promo')
  })

  it('falls back to the featured print when no print matches the filters', () => {
    expect(oracleDisplayPrint(prints, 'm10', { sets: ['zzz'], rarities: [] }, today)?.id).toBe('m10')
  })

  it('counts prints per set and detects a released gameplay print', () => {
    expect(Object.fromEntries(setPrintCounts(prints))).toEqual({ lea: 1, m10: 2, pmei: 1 })
    expect(hasReleasedGameplayPrint(prints)).toBe(true)
    expect(hasReleasedGameplayPrint(grouped([{ base: print({ is_released: false }) }], [promo]))).toBe(false)
    expect(
      hasReleasedGameplayPrint(
        grouped([{ base: print({ id: 'b', is_released: false }), variations: [print({ id: 'v', is_released: true })] }]),
      ),
    ).toBe(true)
  })
})
