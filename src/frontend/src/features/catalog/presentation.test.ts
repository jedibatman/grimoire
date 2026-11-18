import { describe, expect, it } from 'vitest'

import { card, face, print, summary } from '@/app/catalogFixtures'

import {
  colorLabel,
  enlargedImage,
  faceAt,
  featuredImage,
  formatLabel,
  oracleReleaseBadge,
  priceRows,
  printReleaseBadge,
  printRowTitle,
  resultImage,
  resultReleaseBadge,
  safeHttpsUrl,
  typeLabel,
} from './presentation'

describe('catalog presentation', () => {
  it('falls back to the front face for an out-of-range face', () => {
    const split = card({ card_faces: [face({ name: 'Fire' }), face({ index: 1, name: 'Ice' })] })
    expect(faceAt(split, 1)?.name).toBe('Ice')
    expect(faceAt(split, 5)?.name).toBe('Fire')
    expect(faceAt(card({ card_faces: [] }), 0)).toBeNull()
  })

  it('chooses featured and enlarged images from the print first, then the card', () => {
    const shown = print({ card_faces: [face({ image_uri: null, thumbnail_uri: 'https://img/thumb.jpg', modal_image_uri: null })] })
    const oracle = card({ card_faces: [face({ image_uri: 'https://img/card.jpg', modal_image_uri: 'https://img/card-large.jpg' })] })

    expect(featuredImage(shown, oracle, 0)).toBe('https://img/thumb.jpg')
    expect(featuredImage(null, oracle, 0)).toBe('https://img/card-large.jpg')
    expect(enlargedImage(shown, oracle, 0)).toBe('https://img/thumb.jpg')
    const bare = print({ card_faces: [face({ image_uri: null, thumbnail_uri: null, modal_image_uri: null })] })
    expect(enlargedImage(bare, oracle, 0)).toBe('https://img/card-large.jpg')
  })

  it('shows a result’s display print image and only an unreleased badge', () => {
    const preview = print({ is_released: false, released_at: '2027-02-01', card_faces: [face({ image_uri: 'https://img/preview.jpg' })] })
    expect(resultImage(summary({ display_print: preview }))).toBe('https://img/preview.jpg')
    expect(resultImage(summary({ card_faces: [], image_uri: null, thumbnail_uri: 'https://img/t.jpg' }))).toBe('https://img/t.jpg')
    expect(resultReleaseBadge(summary())).toBeNull()
    expect(resultReleaseBadge(summary({ display_print: preview }))).toBe('Preview')
    expect(resultReleaseBadge(summary({ is_released: false, released_at: null }))).toBe('Pending')
  })

  it('labels print and Oracle releases in Phoenix’s variants', () => {
    expect(printReleaseBadge(print())).toEqual({ label: 'Released • Aug 5, 1993', tone: 'released' })
    expect(printReleaseBadge(print({ is_released: false, released_at_display: null }))).toEqual({
      label: 'Preview • —',
      tone: 'pending',
    })
    expect(oracleReleaseBadge(print(), true)).toEqual({ label: 'Released • Aug 5, 1993', tone: 'released' })
    expect(oracleReleaseBadge(print({ is_released: false }), true)).toEqual({
      label: 'Released card • preview print',
      tone: 'mixed',
    })
    expect(oracleReleaseBadge(print({ is_released: false, released_at_display: 'Feb 1, 2027' }), false)).toEqual({
      label: 'Preview • Feb 1, 2027',
      tone: 'pending',
    })
    expect(oracleReleaseBadge(null, false)).toEqual({ label: 'Release pending', tone: 'pending' })
  })

  it('lists only the prices the server displayed, in a fixed order', () => {
    expect(priceRows({ eur: '€1.00', usd: '$1.50', usd_foil: null, usd_etched: '' })).toEqual([
      { label: 'USD', value: '$1.50' },
      { label: 'EUR', value: '€1.00' },
    ])
    expect(priceRows({})).toEqual([])
  })

  it('formats filter and row labels', () => {
    expect(colorLabel('U')).toBe('Blue')
    expect(colorLabel('Q')).toBe('Q')
    expect(formatLabel('mythic_rare')).toBe('Mythic rare')
    expect(typeLabel('CREATURE')).toBe('Creature')
    expect(printRowTitle(print(), false)).toBe('Limited Edition Alpha')
    expect(printRowTitle(print(), true)).toBe('Limited Edition Alpha #161')
  })

  it('accepts only absolute https references to the image hosts the shell policy allows', () => {
    expect(safeHttpsUrl('https://cards.scryfall.io/a.jpg')).toBe('https://cards.scryfall.io/a.jpg')
    expect(safeHttpsUrl('https://svgs.scryfall.io/card-symbols/R.svg')).toBe('https://svgs.scryfall.io/card-symbols/R.svg')
    for (const unsafe of [
      'http://cards.scryfall.io/a.jpg',
      'https://img.test/a.jpg',
      'https://scryfall.com/card/lea/161',
      'https://cards.scryfall.io.evil.test/a.jpg',
      'https://evil.test/cards.scryfall.io/a.jpg',
      'https://cards.scryfall.io:8443/a.jpg',
      'https://user@cards.scryfall.io/a.jpg',
      'javascript:alert(1)',
      '/relative.jpg',
      'data:image/png;base64,AA',
      '',
      null,
      undefined,
    ]) {
      expect(safeHttpsUrl(unsafe), String(unsafe)).toBeNull()
    }
  })
})
