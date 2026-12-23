import { describe, expect, it } from 'vitest'

import { safeHttpsUrl, setSymbolTint } from './presentation'

describe('card presentation', () => {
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

  it('tints the set symbol of an uncommon, rare, or mythic print, in any case, and no other', () => {
    expect(setSymbolTint('uncommon')).toBe('uncommon')
    expect(setSymbolTint('rare')).toBe('rare')
    expect(setSymbolTint('RARE')).toBe('rare')
    expect(setSymbolTint('Mythic')).toBe('mythic')
    for (const plain of ['common', 'special', 'bonus', '', 'epic', null, undefined]) {
      expect(setSymbolTint(plain), String(plain)).toBeNull()
    }
  })
})
