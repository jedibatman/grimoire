import {
  getCatalogCard,
  getCatalogFilterOptions,
  getCatalogPrint,
  listCatalogCardPrints,
  searchCatalogCards,
} from '@/api'

import type { CatalogListState } from './urlState'

export const catalogQueryKeys = {
  all: ['catalog'] as const,
  search: (state: CatalogListState) =>
    [
      'catalog',
      'cards',
      'search',
      {
        q: state.q,
        page: state.page,
        sets: state.sets,
        rarities: state.rarities,
        colors: state.colors,
        types: state.types,
        keywords: state.keywords,
      },
    ] as const,
  card: (id: string) => ['catalog', 'cards', 'detail', id] as const,
  prints: (id: string) => ['catalog', 'cards', 'prints', id] as const,
  print: (id: string) => ['catalog', 'prints', 'detail', id] as const,
  filterOptions: ['catalog', 'filter-options'] as const,
}

export function catalogSearchQuery(state: CatalogListState) {
  return {
    queryKey: catalogQueryKeys.search(state),
    queryFn: ({ signal }: { signal: AbortSignal }) => searchCatalogCards(state, { signal }),
  }
}

export function catalogCardQuery(id: string) {
  return {
    queryKey: catalogQueryKeys.card(id),
    queryFn: ({ signal }: { signal: AbortSignal }) => getCatalogCard(id, { signal }),
  }
}

export function catalogPrintsQuery(id: string) {
  return {
    queryKey: catalogQueryKeys.prints(id),
    queryFn: ({ signal }: { signal: AbortSignal }) => listCatalogCardPrints(id, { signal }),
  }
}

export function catalogPrintQuery(id: string) {
  return {
    queryKey: catalogQueryKeys.print(id),
    queryFn: ({ signal }: { signal: AbortSignal }) => getCatalogPrint(id, { signal }),
  }
}

export function catalogFilterOptionsQuery() {
  return {
    queryKey: catalogQueryKeys.filterOptions,
    queryFn: ({ signal }: { signal: AbortSignal }) => getCatalogFilterOptions({ signal }),
    // The options change only when the catalog is imported again.
    staleTime: 5 * 60_000,
  }
}
