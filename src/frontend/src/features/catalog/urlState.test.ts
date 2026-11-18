import { describe, expect, it } from 'vitest'

import targetDocument from '../../../../backend/Grimoire.Server/openapi/grimoire-target.json?raw'

import {
  activeFilterCount,
  defaultCatalogListState,
  isCanonicalCatalogQuery,
  maxCatalogPage,
  maxSearchCodePoints,
  normalizeFilterValues,
  parseCatalogQuery,
  parsePage,
  searchTextTooLong,
  toCatalogQuery,
  toggleFilterValue,
  withoutFilters,
  withoutFilterValue,
  type CatalogListState,
} from './urlState'

interface ParameterShape {
  name?: unknown
  in?: unknown
  schema?: { maximum?: unknown; maxLength?: unknown }
}

function state(overrides: Partial<CatalogListState> = {}): CatalogListState {
  return { ...defaultCatalogListState, sets: [], rarities: [], colors: [], types: [], ...overrides }
}

describe('catalog URL state', () => {
  it('omits defaults when serializing', () => {
    expect(toCatalogQuery(state())).toEqual({})
    expect(toCatalogQuery(state({ q: '   ' }))).toEqual({})
    expect(toCatalogQuery(state({ q: ' bolt ' }))).toEqual({ q: 'bolt' })
    expect(toCatalogQuery(state({ page: 4 }))).toEqual({ page: '4' })
    expect(toCatalogQuery(state({ sets: ['lea', ' '], colors: ['r'] }))).toEqual({
      'sets[]': ['LEA'],
      'colors[]': ['R'],
    })
  })

  it('round-trips state through the URL query with bracketed filter keys', () => {
    const original = state({ q: 'bolt', page: 3, sets: ['M10', 'LEA'], rarities: ['rare'], colors: ['R', 'G'], types: ['instant'] })
    const query = toCatalogQuery(original)

    expect(query).toEqual({
      q: 'bolt',
      page: '3',
      'sets[]': ['M10', 'LEA'],
      'rarities[]': ['rare'],
      'colors[]': ['R', 'G'],
      'types[]': ['instant'],
    })
    expect(parseCatalogQuery(query as Parameters<typeof parseCatalogQuery>[0])).toEqual(original)
  })

  it('reconstructs defaults from missing, blank, repeated, or malformed values', () => {
    expect(parseCatalogQuery({})).toEqual(state())
    expect(parseCatalogQuery({ q: '  ', page: '' })).toEqual(state())
    expect(parseCatalogQuery({ q: ['bolt', 'shock'], page: ['2', '5'] })).toEqual(state({ q: 'bolt', page: 2 }))
    expect(parseCatalogQuery({ q: null, page: null })).toEqual(state())
    for (const page of ['0', '-1', '1.5', '2e3', ' 2', '0x10', 'abc', '2147483648', '99999999999999999999']) {
      expect(parseCatalogQuery({ page }).page).toBe(1)
    }
    expect(parseCatalogQuery({ page: '2147483647' }).page).toBe(maxCatalogPage)
    expect(parseCatalogQuery({ page: '007' }).page).toBe(7)
  })

  it('applies each filter key’s case rule, trims, drops blanks, and keeps the first duplicate', () => {
    expect(
      parseCatalogQuery({
        'sets[]': [' lea', 'LEA', '', 'm10'],
        'rarities[]': ['Rare', 'rare', 'MYTHIC'],
        'colors[]': ['r', 'R', 'g'],
        'types[]': ['Instant', ' instant '],
      }),
    ).toEqual(state({ sets: ['LEA', 'M10'], rarities: ['rare', 'mythic'], colors: ['R', 'G'], types: ['instant'] }))
    expect(normalizeFilterValues('sets', ['a', ' A ', 'b'])).toEqual(['A', 'B'])
  })

  it('reads hand-written plain filter keys after the bracketed ones', () => {
    expect(parseCatalogQuery({ 'sets[]': 'lea', sets: ['m10', 'LEA'] }).sets).toEqual(['LEA', 'M10'])
    expect(isCanonicalCatalogQuery({ sets: 'LEA' })).toBe(false)
  })

  it('flags non-canonical queries', () => {
    expect(isCanonicalCatalogQuery({})).toBe(true)
    expect(isCanonicalCatalogQuery({ q: 'bolt', page: '2' })).toBe(true)
    expect(isCanonicalCatalogQuery({ 'sets[]': ['LEA', 'M10'], 'colors[]': 'R' })).toBe(true)
    expect(isCanonicalCatalogQuery({ page: '1' })).toBe(false)
    expect(isCanonicalCatalogQuery({ page: '0' })).toBe(false)
    expect(isCanonicalCatalogQuery({ q: '' })).toBe(false)
    expect(isCanonicalCatalogQuery({ q: ' bolt' })).toBe(false)
    expect(isCanonicalCatalogQuery({ q: 'bolt', utm: 'x' })).toBe(false)
    expect(isCanonicalCatalogQuery({ q: ['bolt'] })).toBe(true)
    expect(isCanonicalCatalogQuery({ q: ['bolt', 'shock'] })).toBe(false)
    expect(isCanonicalCatalogQuery({ 'sets[]': 'lea' })).toBe(false)
    expect(isCanonicalCatalogQuery({ 'sets[]': ['LEA', 'LEA'] })).toBe(false)
    expect(isCanonicalCatalogQuery({ q: null })).toBe(false)
  })

  it('counts search text length in code points, so astral characters count once', () => {
    expect(searchTextTooLong('x'.repeat(200))).toBe(false)
    expect(searchTextTooLong(`  ${'x'.repeat(200)}  `)).toBe(false)
    expect(searchTextTooLong('x'.repeat(201))).toBe(true)
    // 200 astral characters are 400 UTF-16 code units but only 200 code points.
    expect(searchTextTooLong('🜁'.repeat(200))).toBe(false)
    expect(searchTextTooLong('🜁'.repeat(201))).toBe(true)
  })

  it('toggles, removes, and clears filters, returning to the first page', () => {
    const start = state({ q: 'bolt', page: 4, sets: ['LEA'] })

    const added = toggleFilterValue(start, 'sets', 'm10')
    expect(added).toEqual(state({ q: 'bolt', page: 1, sets: ['LEA', 'M10'] }))
    expect(toggleFilterValue(added, 'sets', 'lea').sets).toEqual(['M10'])
    expect(toggleFilterValue(start, 'rarities', 'Rare').rarities).toEqual(['rare'])
    expect(withoutFilterValue(added, 'sets', 'LEA')).toEqual(state({ q: 'bolt', sets: ['M10'] }))
    expect(activeFilterCount(state({ sets: ['LEA'], colors: ['R', 'G'] }))).toBe(3)
    expect(withoutFilters(state({ q: 'bolt', page: 3, sets: ['LEA'], types: ['instant'] }))).toEqual(state({ q: 'bolt' }))
  })

  it('parses pages strictly', () => {
    expect(parsePage(null)).toBe(1)
    expect(parsePage('12')).toBe(12)
    expect(parsePage('+3')).toBe(1)
  })

  it('keeps the page cap and search length equal to the OpenAPI limits', () => {
    const document = JSON.parse(targetDocument) as {
      paths: Record<string, { get?: { parameters?: ParameterShape[] } }>
    }
    const parameters = document.paths['/app-api/catalog/mtg/cards']?.get?.parameters ?? []
    const pageParameter = parameters.find((parameter) => parameter.name === 'page' && parameter.in === 'query')

    const searchParameter = parameters.find((parameter) => parameter.name === 'q' && parameter.in === 'query')

    expect(pageParameter?.schema?.maximum).toBe(maxCatalogPage)
    expect(searchParameter?.schema?.maxLength).toBe(maxSearchCodePoints)
    expect(parameters.map((parameter) => parameter.name)).toEqual(['q', 'page', 'sets[]', 'rarities[]', 'colors[]', 'types[]'])
  })
})
