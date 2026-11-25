import { computed } from 'vue'

import { loadAnalyticsDashboard } from '@/api'
import { currentSession } from '@/shared/session'

/** Dashboard reads are keyed by the signed-in owner, so one owner's dashboard never answers for another. */
export const analyticsQueryKeys = {
  all: ['analytics'] as const,
  dashboard: (owner: string) => ['analytics', owner, 'dashboard'] as const,
}

/**
 * The signed-in owner's id when the session status reports the analytics capability, else an
 * empty string, which keeps the dashboard read disabled. The route guard already turns such a
 * session away; this keeps the view from ever asking for the dashboard without it.
 */
export function useAnalyticsOwner() {
  return computed(() => {
    const session = currentSession.value
    return session?.ok === true && session.data.authenticated && session.data.hasAnalyticsCapability ? session.data.userId : ''
  })
}

/**
 * One load per visit: a load may capture today's snapshot, and the page takes no push updates,
 * so it reads when the view opens and never on focus, reconnect, or a timer. Leaving drops the
 * read, so coming back loads again rather than showing an older one.
 */
export function analyticsDashboardQuery(owner: string) {
  return {
    queryKey: analyticsQueryKeys.dashboard(owner),
    queryFn: ({ signal }: { signal: AbortSignal }) => loadAnalyticsDashboard({ signal }),
    enabled: owner !== '',
    staleTime: Infinity,
    gcTime: 0,
    refetchOnMount: 'always',
    refetchOnWindowFocus: false,
    refetchOnReconnect: false,
  } as const
}
