import type { LocationQuery, LocationQueryRaw } from 'vue-router'

/**
 * Catalog search state owned by the URL query, shared by the list, Oracle detail, and print
 * routes. `q === ''` means browse; `page` is one-based. Filter lists keep their first-seen order.
 */
export interface CatalogListState {
  q: string
  page: number
  sets: string[]
  rarities: string[]
  colors: string[]
  types: string[]
}

export type CatalogFilterKey = 'sets' | 'rarities' | 'colors' | 'types'

export const catalogFilterKeys: readonly CatalogFilterKey[] = ['sets', 'rarities', 'colors', 'types']

export const defaultCatalogListState: Readonly<CatalogListState> = {
  q: '',
  page: 1,
  sets: [],
  rarities: [],
  colors: [],
  types: [],
}

/** Largest page the target accepts; anything else selects page 1, as the server does. */
export const maxCatalogPage = 2_147_483_647

/** Longest search text the target accepts, in Unicode code points after trimming. */
export const maxSearchCodePoints = 200

/** Case rule per filter key, as Phoenix applies it: sets and colors upper, the rest lower. */
const filterCase: Readonly<Record<CatalogFilterKey, (value: string) => string>> = {
  sets: (value) => value.toUpperCase(),
  rarities: (value) => value.toLowerCase(),
  colors: (value) => value.toUpperCase(),
  types: (value) => value.toLowerCase(),
}

function strings(value: LocationQuery[string] | undefined): string[] {
  if (value === undefined || value === null) {
    return []
  }
  return (Array.isArray(value) ? value : [value]).filter((item): item is string => typeof item === 'string')
}

function first(value: LocationQuery[string] | undefined): string | null {
  return strings(value)[0] ?? null
}

/** Digits only, from 1 to the server's maximum; anything else is page 1. */
export function parsePage(raw: string | null): number {
  if (raw === null || !/^\d+$/u.test(raw)) {
    return 1
  }
  const page = Number(raw)
  return page >= 1 && page <= maxCatalogPage ? page : 1
}

/** Trims, drops blanks, applies the key's case rule, and removes duplicates, keeping the first. */
export function normalizeFilterValues(key: CatalogFilterKey, values: readonly string[]): string[] {
  const kept: string[] = []
  for (const value of values) {
    const trimmed = value.trim()
    if (trimmed === '') {
      continue
    }
    const normalized = filterCase[key](trimmed)
    if (!kept.includes(normalized)) {
      kept.push(normalized)
    }
  }
  return kept
}

/**
 * Reconstructs catalog state from a URL query. Filters are read from the bracket keys
 * (`sets[]`) and, for hand-written URLs, the plain keys (`sets`). Unknown keys are ignored.
 */
export function parseCatalogQuery(query: LocationQuery): CatalogListState {
  const state: CatalogListState = {
    q: (first(query['q']) ?? '').trim(),
    page: parsePage(first(query['page'])),
    sets: [],
    rarities: [],
    colors: [],
    types: [],
  }
  for (const key of catalogFilterKeys) {
    state[key] = normalizeFilterValues(key, [...strings(query[`${key}[]`]), ...strings(query[key])])
  }
  return state
}

/** Serializes state to the canonical URL query, omitting defaults (blank `q`, page 1, empty filters). */
export function toCatalogQuery(state: CatalogListState): LocationQueryRaw {
  const query: LocationQueryRaw = {}
  const q = state.q.trim()
  if (q) {
    query['q'] = q
  }
  if (state.page !== 1) {
    query['page'] = String(state.page)
  }
  for (const key of catalogFilterKeys) {
    const values = normalizeFilterValues(key, state[key])
    if (values.length > 0) {
      query[`${key}[]`] = values
    }
  }
  return query
}

function pairs(query: LocationQuery | LocationQueryRaw): string[] {
  return Object.entries(query)
    .flatMap(([key, value]) => (Array.isArray(value) ? value : [value]).map((item) => `${key}=${String(item)}`))
    .sort()
}

/** True when the query already is the canonical form of the state it parses to. */
export function isCanonicalCatalogQuery(query: LocationQuery): boolean {
  const canonical = pairs(toCatalogQuery(parseCatalogQuery(query)))
  const current = pairs(query)
  return (
    Object.values(query).every((value) => value !== null && (!Array.isArray(value) || value.every((item) => item !== null))) &&
    canonical.length === current.length &&
    canonical.every((pair, index) => pair === current[index])
  )
}

/** Search text the server would refuse: more than 200 code points, so astral characters count once. */
export function searchTextTooLong(q: string): boolean {
  return [...q.trim()].length > maxSearchCodePoints
}

/** The number of active filter values. */
export function activeFilterCount(state: CatalogListState): number {
  return catalogFilterKeys.reduce((count, key) => count + state[key].length, 0)
}

/** Adds the value when absent and removes it when present, applying the key's case rule. */
export function toggleFilterValue(state: CatalogListState, key: CatalogFilterKey, value: string): CatalogListState {
  const normalized = filterCase[key](value.trim())
  const values = state[key].includes(normalized)
    ? state[key].filter((item) => item !== normalized)
    : [...state[key], normalized]
  return { ...state, page: 1, [key]: values }
}

/** The state without one filter value; a filter change returns to the first page. */
export function withoutFilterValue(state: CatalogListState, key: CatalogFilterKey, value: string): CatalogListState {
  return { ...state, page: 1, [key]: state[key].filter((item) => item !== value) }
}

/** The state with every filter cleared and the search text kept. */
export function withoutFilters(state: CatalogListState): CatalogListState {
  return { ...state, page: 1, sets: [], rarities: [], colors: [], types: [] }
}
