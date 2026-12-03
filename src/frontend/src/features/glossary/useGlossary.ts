import { keepPreviousData, useQuery } from '@tanstack/vue-query'
import type { MaybeRefOrGetter } from 'vue'
import { toValue } from 'vue'

import { getMechanic, listMechanics } from '@/api'

import { glossarySearchTooLong, type GlossaryListState } from './urlState'

/** A rules edition changes only when the owner ingests one, so reads stay fresh for five minutes. */
const staleTime = 5 * 60_000

export const glossaryQueryKeys = {
  list: (state: GlossaryListState) => ['glossary', 'list', state.q, state.kind, state.status] as const,
  mechanic: (id: string) => ['glossary', 'mechanic', id] as const,
}

/**
 * The mechanic list for a URL state. A search text longer than the server accepts sends no
 * request. The previous answer stays on screen while a new search loads.
 */
export function useMechanicList(state: MaybeRefOrGetter<GlossaryListState>) {
  return useQuery(() => {
    const current = toValue(state)
    return {
      queryKey: glossaryQueryKeys.list(current),
      queryFn: ({ signal }: { signal: AbortSignal }) =>
        listMechanics({ q: current.q, kind: current.kind, status: current.status }, { signal }),
      enabled: !glossarySearchTooLong(current.q),
      placeholderData: keepPreviousData,
      staleTime,
    }
  })
}

/** One mechanic by its identifier. */
export function useMechanic(id: MaybeRefOrGetter<string>) {
  return useQuery(() => {
    const current = toValue(id)
    return {
      queryKey: glossaryQueryKeys.mechanic(current),
      queryFn: ({ signal }: { signal: AbortSignal }) => getMechanic(current, { signal }),
      staleTime,
    }
  })
}
