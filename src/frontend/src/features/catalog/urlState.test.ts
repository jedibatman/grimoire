import { describe, expect, it } from 'vitest'

import type { CatalogUrlContext } from '@/shared/catalogExtensions'
import { collectionUrlContext } from '@/shared/collectionUrlContext'

import appDocument from '../../../../backend/Grimoire.Server/openapi/grimoire.json?raw'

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
  return { ...defaultCatalogListState, sets: [], rarities: [], colors: [], types: [], keywords: [], ...overrides }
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
    const original = state({
      q: 'bolt',
      page: 3,
      sets: ['M10', 'LEA'],
      rarities: ['rare'],
      colors: ['R', 'G'],
      types: ['instant'],
      keywords: ['Flying', 'Ward'],
    })
    const query = toCatalogQuery(original)

    expect(query).toEqual({
      q: 'bolt',
      page: '3',
      'sets[]': ['M10', 'LEA'],
      'rarities[]': ['rare'],
      'colors[]': ['R', 'G'],
      'types[]': ['instant'],
      'keywords[]': ['Flying', 'Ward'],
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

  it('carries keywords as written, trimmed and deduplicated, and clears them with the other filters', () => {
    const parsed = parseCatalogQuery({ 'keywords[]': [' Flying', 'Flying', '', 'Investigate'] })

    expect(parsed).toEqual(state({ keywords: ['Flying', 'Investigate'] }))
    expect(toCatalogQuery(parsed)).toEqual({ 'keywords[]': ['Flying', 'Investigate'] })
    expect(isCanonicalCatalogQuery({ 'keywords[]': ['Flying', 'Investigate'] })).toBe(true)
    expect(isCanonicalCatalogQuery({ 'keywords[]': [' Flying'] })).toBe(false)
    expect(parseCatalogQuery({ keywords: 'Ward' }).keywords).toEqual(['Ward'])
    expect(activeFilterCount(parsed)).toBe(2)
    expect(withoutFilterValue(parsed, 'keywords', 'Flying')).toEqual(state({ keywords: ['Investigate'] }))
    expect(withoutFilters(state({ q: 'bolt', keywords: ['Flying'] }))).toEqual(state({ q: 'bolt' }))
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
    const document = JSON.parse(appDocument) as {
      paths: Record<string, { get?: { parameters?: ParameterShape[] } }>
    }
    const parameters = document.paths['/app-api/catalog/mtg/cards']?.get?.parameters ?? []
    const pageParameter = parameters.find((parameter) => parameter.name === 'page' && parameter.in === 'query')

    const searchParameter = parameters.find((parameter) => parameter.name === 'q' && parameter.in === 'query')

    expect(pageParameter?.schema?.maximum).toBe(maxCatalogPage)
    expect(searchParameter?.schema?.maxLength).toBe(maxSearchCodePoints)
    expect(parameters.map((parameter) => parameter.name)).toEqual([
      'q',
      'page',
      'sets[]',
      'rarities[]',
      'colors[]',
      'types[]',
      'keywords[]',
    ])
  })
})

describe('catalog URL state with a URL context', () => {
  const cardId = '0b9f3c1e-6d2a-4c11-9b7e-2f5a8d4c6e10'
  const printId = '7d1e2f3a-4b5c-4d6e-8f70-81a2b3c4d5e6'

  it('changes nothing when no context is provided', () => {
    const query = { q: 'bolt', acquisition_context: 'pack', return_to: 'show' }
    const parsed = parseCatalogQuery(query)

    expect(parsed).toEqual(state({ q: 'bolt' }))
    expect('context' in parsed).toBe(false)
    expect(toCatalogQuery({ ...parsed, context: { acquisition_context: 'pack' } })).toEqual({ q: 'bolt' })
    expect(isCanonicalCatalogQuery(query)).toBe(false)
  })

  it('preserves the context parameters on the parsed state and the canonical query', () => {
    const query = {
      q: 'bolt',
      'sets[]': ['LEA'],
      acquisition_context: 'pack',
      return_to_card_id: cardId,
      return_to: 'show',
    }
    const parsed = parseCatalogQuery(query, collectionUrlContext)

    expect(parsed).toEqual(
      state({ q: 'bolt', sets: ['LEA'], context: { acquisition_context: 'pack', return_to_card_id: cardId, return_to: 'show' } }),
    )
    expect(toCatalogQuery(parsed, collectionUrlContext)).toEqual(query)
    expect(isCanonicalCatalogQuery(query, collectionUrlContext)).toBe(true)
  })

  it('normalizes context values, dropping unsupported ones', () => {
    expect(
      parseCatalogQuery({ acquisition_context: 'PACK', return_to: 'edit', return_to_card_id: 'not-a-uuid' }, collectionUrlContext)
        .context,
    ).toEqual({})
    expect(
      parseCatalogQuery(
        { acquisition_context: ['single_card', 'pack'], return_to_card_id: cardId.toUpperCase(), return_to: 'index' },
        collectionUrlContext,
      ).context,
    ).toEqual({ acquisition_context: 'single_card', return_to_card_id: cardId, return_to: 'index' })
  })

  it('canonicalizes the list URL under the context', () => {
    expect(isCanonicalCatalogQuery({ acquisition_context: 'single_card' }, collectionUrlContext)).toBe(true)
    expect(isCanonicalCatalogQuery({ acquisition_context: 'PACK' }, collectionUrlContext)).toBe(false)
    expect(isCanonicalCatalogQuery({ return_to_card_id: cardId.toUpperCase() }, collectionUrlContext)).toBe(false)
    expect(isCanonicalCatalogQuery({ acquisition_context: 'pack', utm: 'x' }, collectionUrlContext)).toBe(false)
    expect(isCanonicalCatalogQuery({ page: '1', acquisition_context: 'pack' }, collectionUrlContext)).toBe(false)
    // The dialog keys belong to the current detail URL only; the list drops them.
    expect(isCanonicalCatalogQuery({ add_print: 'true', catalog_print_id: printId }, collectionUrlContext)).toBe(false)

    const unsupported = { q: 'bolt', acquisition_context: 'PACK', return_to: 'show', add_print: '1' }
    expect(toCatalogQuery(parseCatalogQuery(unsupported, collectionUrlContext), collectionUrlContext)).toEqual({
      q: 'bolt',
      return_to: 'show',
    })
  })

  it('round-trips links through the URL and never carries the add-print keys', () => {
    const detailUrl = {
      q: 'bolt',
      page: '2',
      'rarities[]': 'rare',
      acquisition_context: 'pack',
      return_to_card_id: cardId,
      add_print: 'true',
      catalog_print_id: printId,
    }
    const parsed = parseCatalogQuery(detailUrl, collectionUrlContext)
    const link = toCatalogQuery(parsed, collectionUrlContext)

    expect(link).toEqual({ q: 'bolt', page: '2', 'rarities[]': ['rare'], acquisition_context: 'pack', return_to_card_id: cardId })
    expect(parseCatalogQuery(link as Parameters<typeof parseCatalogQuery>[0], collectionUrlContext)).toEqual(parsed)
    // Filter helpers keep the context on the links they build.
    expect(toCatalogQuery(toggleFilterValue(parsed, 'sets', 'lea'), collectionUrlContext)).toMatchObject({
      'sets[]': ['LEA'],
      acquisition_context: 'pack',
      return_to_card_id: cardId,
    })
    expect(toCatalogQuery(withoutFilters(parsed), collectionUrlContext)).toEqual({
      q: 'bolt',
      acquisition_context: 'pack',
      return_to_card_id: cardId,
    })
  })

  it('never lets a context emit the add-print keys or claim a catalog key', () => {
    const greedy: CatalogUrlContext = {
      keys: ['add_print', 'catalog_print_id', 'q', 'sets[]', 'acquisition_context'],
      normalize: () => ({ add_print: 'true', catalog_print_id: printId, q: 'shock', 'sets[]': 'M10', acquisition_context: 'pack' }),
      withholdResults: () => false,
    }
    const parsed = parseCatalogQuery({ q: 'bolt' }, greedy)

    expect(parsed.q).toBe('bolt')
    expect(parsed.context).toEqual({ acquisition_context: 'pack' })
    expect(toCatalogQuery({ ...parsed, context: { add_print: 'true', catalog_print_id: printId } }, greedy)).toEqual({
      q: 'bolt',
      acquisition_context: 'pack',
    })
  })

  it('withholds results in the pack context until an opened set is chosen', () => {
    const withheld = (query: Parameters<typeof parseCatalogQuery>[0]) => {
      const parsed = parseCatalogQuery(query, collectionUrlContext)
      return collectionUrlContext.withholdResults(parsed.context ?? {}, parsed.sets)
    }

    expect(withheld({ acquisition_context: 'pack' })).toBe(true)
    expect(withheld({ acquisition_context: 'pack', q: 'bolt' })).toBe(true)
    expect(withheld({ acquisition_context: 'pack', 'sets[]': 'lea' })).toBe(false)
    expect(withheld({ acquisition_context: 'single_card' })).toBe(false)
    expect(withheld({ acquisition_context: 'PACK' })).toBe(false)
    expect(withheld({})).toBe(false)
  })
})
