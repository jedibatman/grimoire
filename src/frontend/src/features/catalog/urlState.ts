import type { LocationQuery, LocationQueryRaw } from 'vue-router'

/** Catalog list state owned by the URL query. `q === ''` means no search; `page` is one-based. */
export interface CatalogListState {
  q: string
  page: number
}

export const defaultCatalogListState: Readonly<CatalogListState> = { q: '', page: 1 }

/** Largest page the target accepts (the `maximum` on the list operation's `page` parameter). */
export const maxCatalogPage = 107374182

function first(value: LocationQuery[string] | undefined): string | null {
  const candidate = Array.isArray(value) ? value[0] : value
  return typeof candidate === 'string' ? candidate : null
}

function parsePage(raw: string | null): number {
  if (raw === null || !/^\d+$/.test(raw)) {
    return defaultCatalogListState.page
  }
  const page = Number(raw)
  return Number.isSafeInteger(page) && page >= 1 && page <= maxCatalogPage
    ? page
    : defaultCatalogListState.page
}

/**
 * Reconstructs list state from a URL query. Unknown keys are ignored; malformed or out-of-range pages
 * fall back to 1.
 */
export function parseCatalogQuery(query: LocationQuery): CatalogListState {
  return {
    q: (first(query['q']) ?? '').trim(),
    page: parsePage(first(query['page'])),
  }
}

/** Serializes list state to the canonical URL query, omitting defaults (blank `q`, page 1). */
export function toCatalogQuery(state: CatalogListState): LocationQueryRaw {
  const query: LocationQueryRaw = {}
  const q = state.q.trim()
  if (q) {
    query['q'] = q
  }
  if (state.page !== defaultCatalogListState.page) {
    query['page'] = String(state.page)
  }
  return query
}

/** True when the query already is the canonical form of the state it parses to. */
export function isCanonicalCatalogQuery(query: LocationQuery): boolean {
  const canonical = toCatalogQuery(parseCatalogQuery(query))
  const keys = Object.keys(query)
  return (
    keys.length === Object.keys(canonical).length &&
    keys.every((key) => typeof query[key] === 'string' && query[key] === canonical[key])
  )
}
