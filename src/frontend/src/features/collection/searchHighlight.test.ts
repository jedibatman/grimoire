import { describe, expect, it } from 'vitest'

import { highlightParts } from './searchHighlight'

/** The parts as `[text]` for a match and plain text otherwise, for compact expectations. */
function shown(text: string, query: string): string {
  return highlightParts(text, query)
    .map((part) => (part.match ? `[${part.text}]` : part.text))
    .join('')
}

describe('highlightParts', () => {
  it('marks every match whatever its case, left to right without overlap', () => {
    expect(shown('Lightning Bolt', 'bolt')).toBe('Lightning [Bolt]')
    expect(shown('Bolt the bolt', 'BOLT')).toBe('[Bolt] the [bolt]')
    expect(shown('aaaa', 'aa')).toBe('[aa][aa]')
    expect(highlightParts('Lightning Bolt', 'bolt')).toEqual([
      { text: 'Lightning ', match: false },
      { text: 'Bolt', match: true },
    ])
  })

  it('answers the text unmarked when nothing matches or the search is blank, and nothing for blank text', () => {
    expect(highlightParts('Wastes', 'bolt')).toEqual([{ text: 'Wastes', match: false }])
    expect(highlightParts('Wastes', '')).toEqual([{ text: 'Wastes', match: false }])
    expect(highlightParts('', 'bolt')).toEqual([])
  })

  it('lowers each code point on its own, so a capital sigma matches its plain lower form anywhere', () => {
    // Lowering the whole string would turn the last Σ into a final ς, which the server does not do.
    expect(shown('ΟΔΟΣ', 'οδοσ')).toBe('[ΟΔΟΣ]')
  })

  it('never splits a character outside the basic plane', () => {
    // Deseret capital and small long I are one code point each, two UTF-16 units each.
    expect(shown('\u{10400}bolt', '\u{10428}')).toBe('[\u{10400}]bolt')
    expect(shown('\u{1D49C} bolt', 'bolt')).toBe('\u{1D49C} [bolt]')
  })

  it('shows a field without a mark where lowering a code point would change the length', () => {
    // JavaScript lowers İ to i and a combining dot: two code points.
    expect('İ'.toLowerCase()).toHaveLength(2)
    expect(highlightParts('İstanbul Bolt', 'bolt')).toEqual([{ text: 'İstanbul Bolt', match: false }])
    expect(highlightParts('Istanbul', 'İs')).toEqual([{ text: 'Istanbul', match: false }])
  })

  it('keeps markup as text for the view to escape', () => {
    expect(highlightParts('<b>bolt</b>', 'bolt')).toEqual([
      { text: '<b>', match: false },
      { text: 'bolt', match: true },
      { text: '</b>', match: false },
    ])
  })
})
