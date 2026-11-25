import { computed } from 'vue'

import { checkPlaytestReadiness, getPlaytestSetup, type ApiOutcome, type PlaytestReadiness, type PlaytestSetup } from '@/api'
import { currentSession } from '@/shared/session'

/**
 * Playtest reads are keyed by the signed-in owner, so one owner's setup or readiness never
 * answers for another. A session is not cached here: it lives in the page and is found again
 * through the Session Storage handle.
 */
export const playtestQueryKeys = {
  all: (owner: string) => ['playtest', owner] as const,
  setup: (owner: string, deckId: string) => ['playtest', owner, 'setup', deckId] as const,
  readinessOf: (owner: string, deckId: string) => ['playtest', owner, 'readiness', deckId] as const,
  readiness: (owner: string, deckId: string, opponents: readonly string[]) =>
    ['playtest', owner, 'readiness', deckId, ...opponents] as const,
}

/** The signed-in owner's id, or an empty key part while the session is unknown. */
export function useOwner() {
  return computed(() => {
    const session = currentSession.value
    return session?.ok === true && session.data.authenticated ? session.data.userId : ''
  })
}

export function setupQuery(owner: string, deckId: string) {
  return {
    queryKey: playtestQueryKeys.setup(owner, deckId),
    queryFn: ({ signal }: { signal: AbortSignal }): Promise<ApiOutcome<PlaytestSetup>> => getPlaytestSetup(deckId, { signal }),
  }
}

/** Readiness is a preview with no side effect; it runs only when the owner asks, so it never refetches on its own. */
export function readinessQuery(owner: string, deckId: string, opponents: readonly string[]) {
  return {
    queryKey: playtestQueryKeys.readiness(owner, deckId, opponents),
    queryFn: ({ signal }: { signal: AbortSignal }): Promise<ApiOutcome<PlaytestReadiness>> =>
      checkPlaytestReadiness(deckId, opponents, { signal }),
    staleTime: Infinity,
    refetchOnWindowFocus: false,
  }
}

const uuidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/iu

/** The route's deck identifier, lowercased, or `null` when it is not a UUID. */
export function normalizeDeckId(raw: unknown): string | null {
  return typeof raw === 'string' && uuidPattern.test(raw) ? raw.toLowerCase() : null
}
