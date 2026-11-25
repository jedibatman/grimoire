import { useQueryClient } from '@tanstack/vue-query'

import { getAdminJob, loadAdminConsole, loadAdminUsage, type AdminProblem } from '@/api'
import { reportAdministratorDenied } from '@/shared/session'

export const adminQueryKeys = {
  all: ['admin'] as const,
  console: ['admin', 'console'] as const,
  job: (id: string) => ['admin', 'jobs', id] as const,
  usage: ['admin', 'usage'] as const,
}

/**
 * The views take no push updates: a read happens when a view opens, when the user retries, and
 * after an action, never on focus, reconnect, or a timer. A view that leaves drops its read, so
 * coming back shows the loading state rather than an older read.
 */
const readOnlyOnRequest = {
  staleTime: Infinity,
  gcTime: 0,
  refetchOnMount: 'always',
  refetchOnWindowFocus: false,
  refetchOnReconnect: false,
} as const

export function adminConsoleQuery() {
  return {
    queryKey: adminQueryKeys.console,
    queryFn: ({ signal }: { signal: AbortSignal }) => loadAdminConsole({ signal }),
    ...readOnlyOnRequest,
  }
}

/** The usage section's own read, apart from the console's, so each loads and degrades on its own. */
export function adminUsageQuery() {
  return {
    queryKey: adminQueryKeys.usage,
    queryFn: ({ signal }: { signal: AbortSignal }) => loadAdminUsage({ signal }),
    ...readOnlyOnRequest,
  }
}

export function adminJobQuery(id: string) {
  return {
    queryKey: adminQueryKeys.job(id),
    queryFn: ({ signal }: { signal: AbortSignal }) => getAdminJob(id, { signal }),
    ...readOnlyOnRequest,
  }
}

/**
 * Handles the `403` Problem (`urn:grimoire:problem:forbidden`) of any admin call: drop every
 * admin read so no console data stays on screen, then let session handling recheck the status
 * (the Admin link goes) and leave for home with the denial announced. Resolves true when it
 * handled the problem.
 */
export function useAdministratorDenial(): (problem: AdminProblem) => boolean {
  const queryClient = useQueryClient()
  return (problem) => {
    if (problem.kind !== 'forbidden') {
      return false
    }
    queryClient.removeQueries({ queryKey: adminQueryKeys.all })
    void reportAdministratorDenied()
    return true
  }
}
