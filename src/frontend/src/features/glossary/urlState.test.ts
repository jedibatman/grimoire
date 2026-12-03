import { describe, expect, it } from 'vitest'

import {
  glossarySearchTooLong,
  isCanonicalGlossaryQuery,
  isFiltered,
  parseGlossaryQuery,
  toGlossaryQuery,
} from './urlState'

describe('glossary URL state', () => {
  it('reads q, kind, and status, trimming the search and taking the first of repeated keys', () => {
    expect(parseGlossaryQuery({ q: '  fly ', kind: ['keyword_action', 'keyword_ability'], status: 'partial' })).toEqual({
      q: 'fly',
      kind: 'keyword_action',
      status: 'partial',
    })
  })

  it('drops an unknown kind or status, and ignores other keys', () => {
    expect(parseGlossaryQuery({ kind: 'ability_word', status: 'supported', page: '2' })).toEqual({ q: '', kind: '', status: '' })
    expect(parseGlossaryQuery({ status: 'engine_status' })).toEqual({ q: '', kind: '', status: '' })
  })

  it('writes the canonical query with blanks omitted, keeping status as status', () => {
    expect(toGlossaryQuery({ q: '', kind: '', status: '' })).toEqual({})
    expect(toGlossaryQuery({ q: ' ward ', kind: 'keyword_ability', status: 'no_capability_needed' })).toEqual({
      q: 'ward',
      kind: 'keyword_ability',
      status: 'no_capability_needed',
    })
  })

  it('round-trips a canonical query and flags one that is not', () => {
    const query = { q: 'ward', kind: 'keyword_ability', status: 'implemented' }
    expect(toGlossaryQuery(parseGlossaryQuery(query))).toEqual(query)
    expect(isCanonicalGlossaryQuery(query)).toBe(true)
    expect(isCanonicalGlossaryQuery({})).toBe(true)
    expect(isCanonicalGlossaryQuery({ q: '' })).toBe(false)
    expect(isCanonicalGlossaryQuery({ kind: 'bogus' })).toBe(false)
    expect(isCanonicalGlossaryQuery({ q: ' ward' })).toBe(false)
    expect(isCanonicalGlossaryQuery({ q: 'ward', page: '2' })).toBe(false)
  })

  it('counts search length in code points after trimming, up to 100', () => {
    expect(glossarySearchTooLong('a'.repeat(100))).toBe(false)
    expect(glossarySearchTooLong(` ${'a'.repeat(100)} `)).toBe(false)
    expect(glossarySearchTooLong('a'.repeat(101))).toBe(true)
    // Each of these is two UTF-16 units but one code point.
    expect(glossarySearchTooLong('\u{1F0A1}'.repeat(100))).toBe(false)
    expect(glossarySearchTooLong('\u{1F0A1}'.repeat(101))).toBe(true)
  })

  it('knows when a search or filter is set', () => {
    expect(isFiltered({ q: '', kind: '', status: '' })).toBe(false)
    expect(isFiltered({ q: 'x', kind: '', status: '' })).toBe(true)
    expect(isFiltered({ q: '', kind: 'keyword_action', status: '' })).toBe(true)
    expect(isFiltered({ q: '', kind: '', status: 'partial' })).toBe(true)
  })
})
