import { describe, expect, it } from 'vitest'

import { formatCount } from './numbers'

describe('formatCount', () => {
  it.each([
    [0, '0'],
    [999, '999'],
    [1_000, '1,000'],
    [11_718, '11,718'],
  ])('writes %i as %s', (count, text) => {
    expect(formatCount(count)).toBe(text)
  })
})
