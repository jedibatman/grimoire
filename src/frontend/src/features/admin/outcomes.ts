import { nextTick, onBeforeUnmount, readonly, ref, watch, type Ref } from 'vue'

import { cancelAdminJob, retryAdminJob, type AdminCatalogJobSummary, type AdminProblem } from '@/api'
import { refreshSession } from '@/shared/session'

import {
  actionConfirmCopy,
  actionFailedCopy,
  actionIneligibleCopy,
  actionMissingCopy,
  actionSuccessCopy,
  type JobAction,
} from './presentation'

/**
 * A view's own outcome regions: a polite status for what worked and an alert for what did not.
 * Both stay mounted and start empty, so their text is announced when it arrives; setting the
 * same text again re-announces it.
 */
export function useOutcomeMessages() {
  const status = ref('')
  const alert = ref('')
  let unmounted = false
  onBeforeUnmount(() => {
    unmounted = true
  })

  async function report(tone: 'status' | 'alert', text: string): Promise<void> {
    if (unmounted) {
      return
    }
    status.value = ''
    alert.value = ''
    await nextTick()
    if (!unmounted) {
      ;(tone === 'status' ? status : alert).value = text
    }
  }

  return { status, alert, report, isUnmounted: () => unmounted }
}

/**
 * Problems that other handling owns, so a view adds nothing: a changed principal (session
 * handling rechecks, says nothing was saved, and remounts) and an ended session (the transport
 * signals expiry, and the route goes to sign-in).
 */
export function handledElsewhere(problem: AdminProblem): boolean {
  return problem.kind === 'principal-changed' || problem.kind === 'unauthenticated'
}

/**
 * A view read that answered `401` while session handling does not read the browser as signed out.
 * The transport already asked for a session recheck, and a signed-out answer goes to sign-in;
 * this waits for that recheck (sharing it when it is still running) and turns true when it still
 * reads signed in or could not tell, so the view shows its failed state rather than nothing.
 */
export function useUnconfirmedSignOut(problem: Readonly<Ref<AdminProblem | null>>): Readonly<Ref<boolean>> {
  const unconfirmed = ref(false)
  watch(
    problem,
    async (current) => {
      unconfirmed.value = false
      if (current?.kind !== 'unauthenticated') {
        return
      }
      const session = await refreshSession()
      unconfirmed.value = problem.value === current && !(session.ok && !session.data.authenticated)
    },
    { immediate: true },
  )
  return readonly(unconfirmed)
}

/** What the confirmation dialog asks. */
export interface ConfirmRequest {
  heading: string
  message: string
  confirmLabel: string
}

interface ConfirmDialog {
  ask: (request: ConfirmRequest, from: HTMLElement | null) => Promise<boolean>
}

/**
 * Retry and cancel, shared by the console and the job view: confirm first and send nothing on a
 * decline, then announce the outcome and re-read the view. The outcome branches on the Problem
 * type only.
 */
export function useJobActions(options: {
  dialog: Readonly<Ref<ConfirmDialog | null>>
  report: (tone: 'status' | 'alert', text: string) => Promise<void>
  deny: (problem: AdminProblem) => boolean
  reread: () => Promise<unknown>
  isUnmounted: () => boolean
}) {
  const busy = ref(false)

  async function run(action: JobAction, job: AdminCatalogJobSummary, opener: HTMLElement | null): Promise<void> {
    if (busy.value || options.dialog.value === null) {
      return
    }
    const confirmed = await options.dialog.value.ask(
      {
        heading: action === 'retry' ? 'Retry This Job?' : 'Cancel This Job?',
        message: actionConfirmCopy(action, job),
        confirmLabel: action === 'retry' ? 'Retry Job' : 'Cancel Job',
      },
      opener,
    )
    if (!confirmed || options.isUnmounted()) {
      return
    }
    busy.value = true
    try {
      const outcome = await (action === 'retry' ? retryAdminJob : cancelAdminJob)(String(job.id))
      if (options.isUnmounted()) {
        return
      }
      if (outcome.ok) {
        void options.report('status', actionSuccessCopy(action, outcome.data))
      } else {
        const problem = outcome.problem
        if (options.deny(problem) || handledElsewhere(problem)) {
          return
        }
        if (problem.kind === 'job-ineligible') {
          void options.report('alert', actionIneligibleCopy(action, problem.job, job.id))
        } else if (problem.kind === 'job-not-found') {
          void options.report('alert', actionMissingCopy(action, job.id))
        } else {
          void options.report('alert', actionFailedCopy(action))
        }
      }
      await options.reread()
    } finally {
      busy.value = false
    }
  }

  return { busy, run }
}
