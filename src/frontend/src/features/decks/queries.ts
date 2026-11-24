import { useQueryClient } from '@tanstack/vue-query'
import { computed, inject, provide, type InjectionKey, type Ref } from 'vue'

import { getDeck, listDecks, type ApiOutcome, type ApiProblem, type DeckList, type DeckWorkspace } from '@/api'
import { announce } from '@/shared/announcer'
import { currentSession } from '@/shared/session'

import { conflictMessage, itemGoneMessage } from './presentation'

/**
 * Deck reads are keyed by the signed-in owner, so one owner's decks never answer for another.
 * Every construction mutation answers the refreshed workspace, which is written into the cache.
 */
export const deckQueryKeys = {
  all: (owner: string) => ['decks', owner] as const,
  list: (owner: string) => ['decks', owner, 'list'] as const,
  workspace: (owner: string, id: string) => ['decks', owner, 'workspace', id] as const,
}

/** The signed-in owner's id, or an empty key part while the session is unknown. */
export function useOwner() {
  return computed(() => {
    const session = currentSession.value
    return session?.ok === true && session.data.authenticated ? session.data.userId : ''
  })
}

export function deckListQuery(owner: string) {
  return {
    queryKey: deckQueryKeys.list(owner),
    queryFn: ({ signal }: { signal: AbortSignal }): Promise<ApiOutcome<DeckList>> => listDecks({ signal }),
  }
}

export function deckWorkspaceQuery(owner: string, id: string) {
  return {
    queryKey: deckQueryKeys.workspace(owner, id),
    queryFn: ({ signal }: { signal: AbortSignal }): Promise<ApiOutcome<DeckWorkspace>> => getDeck(id, { signal }),
  }
}

/** Writes a workspace answered by a mutation (or a create) into the cache, and refreshes the list. */
export function useStoreWorkspace() {
  const queryClient = useQueryClient()
  const owner = useOwner()
  return {
    store(workspace: DeckWorkspace): void {
      const queryKey = deckQueryKeys.workspace(owner.value, workspace.deck.id)
      // A read already in flight would otherwise land after this answer and overwrite it.
      void queryClient.cancelQueries({ queryKey })
      queryClient.setQueryData(queryKey, { ok: true, data: workspace })
    },
    /** Drops the deck list, refetching it if it is on screen; metadata, create, and delete change it. */
    invalidateList(): Promise<void> {
      return queryClient.invalidateQueries({ queryKey: deckQueryKeys.list(owner.value) })
    },
    forget(id: string): void {
      queryClient.removeQueries({ queryKey: deckQueryKeys.workspace(owner.value, id) })
    },
  }
}

/** What a workspace's panels share: the deck, and how a mutation's outcome reaches the screen. */
export interface DeckWorkspaceContext {
  deckId: Readonly<Ref<string>>
  workspace: Readonly<Ref<DeckWorkspace | null>>
  /** Puts the answered workspace on screen. */
  store: (workspace: DeckWorkspace) => void
  /** Refetches the workspace, keeping the current one on screen meanwhile. */
  refetch: () => Promise<void>
  /** Replaces the workspace with a not-found or deck-unavailable state. */
  replace: (problem: ApiProblem) => void
  /**
   * Settles a construction mutation: stores the answered workspace and announces `success`; on
   * a conflict or a vanished card, refetches and says so; on a deck that is gone or unavailable,
   * replaces the workspace. A validation or payload problem is returned for the caller to show
   * in place; any other problem announces `failure`.
   */
  settle: (outcome: ApiOutcome<DeckWorkspace>, success: string, failure: string) => Promise<ApiProblem | null>
}

const contextKey: InjectionKey<DeckWorkspaceContext> = Symbol('deck-workspace')

export function provideDeckWorkspace(deckId: Readonly<Ref<string>>, workspace: Readonly<Ref<DeckWorkspace | null>>): DeckWorkspaceContext {
  const queryClient = useQueryClient()
  const owner = useOwner()
  const key = () => deckQueryKeys.workspace(owner.value, deckId.value)

  const context: DeckWorkspaceContext = {
    deckId,
    workspace,
    store(answered) {
      // A read already in flight would otherwise land after this answer and overwrite it.
      void queryClient.cancelQueries({ queryKey: key() })
      queryClient.setQueryData(key(), { ok: true, data: answered })
    },
    refetch() {
      return queryClient.invalidateQueries({ queryKey: key() })
    },
    replace(problem) {
      void queryClient.cancelQueries({ queryKey: key() })
      queryClient.setQueryData(key(), { ok: false, problem })
    },
    async settle(outcome, success, failure) {
      if (outcome.ok) {
        context.store(outcome.data)
        void announce(success)
        return null
      }
      const problem = outcome.problem
      switch (problem.kind) {
        case 'deck-conflict':
          await context.refetch()
          void announce(conflictMessage)
          return null
        case 'deck-item-not-found':
          await context.refetch()
          void announce(itemGoneMessage)
          return null
        case 'not-found':
        case 'decks-unavailable':
          context.replace(problem)
          return null
        case 'validation':
        case 'payload-too-large':
          return problem
        default:
          void announce(failure)
          return null
      }
    },
  }
  provide(contextKey, context)
  return context
}

export function useDeckWorkspace(): DeckWorkspaceContext {
  const context = inject(contextKey)
  if (!context) {
    throw new Error('Deck workspace panels must render inside the deck workspace.')
  }
  return context
}
