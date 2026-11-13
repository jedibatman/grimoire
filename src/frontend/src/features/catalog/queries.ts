import { getCatalogCard, listCatalogCards } from '@/api'

import type { CatalogListState } from './urlState'

export const catalogQueryKeys = {
  all: ['catalog'] as const,
  list: (state: CatalogListState) => ['catalog', 'cards', 'list', { q: state.q, page: state.page }] as const,
  detail: (id: string) => ['catalog', 'cards', 'detail', id] as const,
}

export function catalogListQuery(state: CatalogListState) {
  return {
    queryKey: catalogQueryKeys.list(state),
    queryFn: ({ signal }: { signal: AbortSignal }) =>
      listCatalogCards({ q: state.q, page: state.page }, { signal }),
  }
}

export function catalogCardQuery(id: string) {
  return {
    queryKey: catalogQueryKeys.detail(id),
    queryFn: ({ signal }: { signal: AbortSignal }) => getCatalogCard(id, { signal }),
  }
}
