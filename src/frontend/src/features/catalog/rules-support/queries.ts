import {
  getCatalogCardRulesSupport,
  getCatalogRulesSupportFormat,
  getCatalogRulesSupportFormats,
  listCatalogRulesSupportFormatCards,
} from '@/api'

import type { RulesSupportListState } from './urlState'

/**
 * Rules support reads never refetch on their own: a failed snapshot build is remembered by the
 * server with a backoff, so focus or reconnect refetches would only repeat the same answer. The
 * user's Retry is the one way to ask again.
 */
const manualOnly = { refetchOnWindowFocus: false, refetchOnReconnect: false } as const

export const rulesSupportQueryKeys = {
  card: (id: string) => ['catalog', 'rules-support', 'card', id] as const,
  formats: ['catalog', 'rules-support', 'formats'] as const,
  format: (format: string) => ['catalog', 'rules-support', 'format', format] as const,
  cards: (format: string, state: RulesSupportListState) =>
    ['catalog', 'rules-support', 'cards', format, { status: state.status, blocker: state.blocker, page: state.page }] as const,
}

export function rulesSupportCardQuery(id: string) {
  return {
    ...manualOnly,
    queryKey: rulesSupportQueryKeys.card(id),
    queryFn: ({ signal }: { signal: AbortSignal }) => getCatalogCardRulesSupport(id, { signal }),
  }
}

export function rulesSupportFormatsQuery() {
  return {
    ...manualOnly,
    queryKey: rulesSupportQueryKeys.formats,
    queryFn: ({ signal }: { signal: AbortSignal }) => getCatalogRulesSupportFormats({ signal }),
  }
}

export function rulesSupportFormatQuery(format: string) {
  return {
    ...manualOnly,
    queryKey: rulesSupportQueryKeys.format(format),
    queryFn: ({ signal }: { signal: AbortSignal }) => getCatalogRulesSupportFormat(format, { signal }),
  }
}

export function rulesSupportCardsQuery(format: string, state: RulesSupportListState) {
  return {
    ...manualOnly,
    queryKey: rulesSupportQueryKeys.cards(format, state),
    queryFn: ({ signal }: { signal: AbortSignal }) =>
      listCatalogRulesSupportFormatCards(format, { status: state.status, blocker: state.blocker, page: state.page }, { signal }),
  }
}
