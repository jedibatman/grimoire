<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { RouterLink, useRouter } from 'vue-router'

import { consumeExternalApproval, previewExternalApproval, type ApiProblem } from '@/api'
import { announce } from '@/shared/announcer'
import { useFocusRecovery } from '@/shared/focusRecovery'
import { takeLinkToken } from '@/shared/linkTokenHolder'
import { notify } from '@/shared/notices'
import { followNext } from '@/shared/returnNavigation'
import { resetSession } from '@/shared/session'

const router = useRouter()

// The view takes the token once and keeps it only in this closure, never in reactive state, the
// URL, or router state. After a refresh or Back the holder is empty, and the page says to reopen
// the link from the email.
const token = takeLinkToken('external-approval')

const reopenMessage = 'This link is no longer available here. Reopen it from your email.'

let unmounted = false
onBeforeUnmount(() => {
  unmounted = true
})

// The provider label from the non-consuming preview: the page names it before any submit.
const providerLabel = ref<string | null>(null)
const previewing = ref(false)
// A preview retry is under way: its Try Again button stays, busy, while the failure text is cleared.
const retrying = ref(false)
const pending = ref(false)
// Once a link is refused, or the token is dropped, it cannot be submitted again from this page.
const spent = ref(false)
// Approved: the page is on its way out, so it offers nothing more.
const succeeded = ref(false)
const failure = ref<string | null>(null)

/** The page's state, which the focus rule watches: the control that had focus may leave with it. */
const phase = computed(() => {
  if (succeeded.value) {
    return 'succeeded'
  }
  if (spent.value) {
    return 'spent'
  }
  if (failure.value !== null || retrying.value) {
    return providerLabel.value === null ? 'preview-failed' : 'approve-failed'
  }
  return providerLabel.value === null ? 'previewing' : 'ready'
})

const panel = ref<HTMLElement | null>(null)
const heading = ref<HTMLElement | null>(null)
const alert = ref<HTMLElement | null>(null)
// A failure that removes the focused control moves focus to its alert; a successful retry, whose
// Try Again button leaves, moves it to the heading.
useFocusRecovery(phase, panel, () => (failure.value === null ? heading.value : alert.value))

function describe(problem: ApiProblem): string {
  switch (problem.kind) {
    case 'invalid-link':
      return 'The external identity confirmation link is invalid or expired.'
    // Nothing was consumed, but the same link would be refused again.
    case 'external-identity-unavailable':
      return 'That external identity cannot be linked here. It belongs to another account, or this account already links that provider.'
    case 'identity-unavailable':
      return 'Approval is unavailable right now. Try again in a moment.'
    case 'rate-limited':
      return problem.retryAfterSeconds === null
        ? 'Too many attempts. Wait a minute, then try again.'
        : `Too many attempts. Try again in ${String(problem.retryAfterSeconds)} seconds.`
    case 'antiforgery':
      return 'This page expired before you approved. Reopen the link from your email.'
    case 'network':
      return 'Grimoire could not reach the server. Check your connection and try again.'
    // The session changed under this page; the link was not used, so it works when reopened.
    case 'reauthentication-required':
    case 'unauthenticated':
    case 'principal-changed':
      return reopenMessage
    default:
      return 'The external identity could not be linked. Reopen the link from your email.'
  }
}

/** Problems that leave the token unspent, so the same page may try again. */
function retryable(problem: ApiProblem): boolean {
  return problem.kind === 'identity-unavailable' || problem.kind === 'network' || problem.kind === 'rate-limited'
}

function refuse(problem: ApiProblem): void {
  spent.value = !retryable(problem)
  failure.value = describe(problem)
}

async function preview(): Promise<void> {
  if (token === null || previewing.value || spent.value || providerLabel.value !== null) {
    return
  }
  previewing.value = true
  try {
    const outcome = await previewExternalApproval({ token })
    if (unmounted) {
      return
    }
    if (outcome.ok) {
      failure.value = null
      providerLabel.value = outcome.data.providerLabel
      return
    }
    refuse(outcome.problem)
  } finally {
    previewing.value = false
  }
}

async function retryPreview(): Promise<void> {
  if (previewing.value) {
    return
  }
  // Cleared first, so a repeat failure changes the alert's text and is announced again.
  retrying.value = true
  failure.value = null
  void announce('Checking this link…')
  try {
    await preview()
  } finally {
    retrying.value = false
  }
}

onMounted(() => {
  void preview()
})

async function approve(): Promise<void> {
  if (token === null || providerLabel.value === null || pending.value || spent.value || succeeded.value) {
    return
  }
  pending.value = true
  failure.value = null
  void announce('Approving…')
  try {
    const outcome = await consumeExternalApproval({ token })
    if (unmounted) {
      return
    }
    if (outcome.ok) {
      succeeded.value = true
      await resetSession()
      notify({ tone: 'success', text: 'The external identity was linked and you are now signed in.' })
      await followNext(router, outcome.data.next)
      return
    }
    refuse(outcome.problem)
  } finally {
    if (!succeeded.value) {
      pending.value = false
    }
  }
}
</script>

<template>
  <section
    ref="panel"
    class="content-panel"
    aria-labelledby="external-approval-title"
  >
    <p class="eyebrow">
      Access
    </p>
    <h1
      id="external-approval-title"
      ref="heading"
      tabindex="-1"
    >
      Approve External Sign-In
    </h1>

    <template v-if="token === null">
      <p
        class="notice notice-error"
        role="alert"
      >
        {{ reopenMessage }}
      </p>
      <RouterLink
        class="text-link"
        :to="{ name: 'log-in' }"
      >
        Go To Sign In
      </RouterLink>
    </template>

    <template v-else>
      <!-- In the tree from the start (an empty notice is only visually hidden), so a failure is
           announced when its text arrives; focus moves here when the control that had it leaves. -->
      <p
        ref="alert"
        class="notice notice-error"
        role="alert"
        tabindex="-1"
        data-testid="external-approval-error"
      >
        {{ failure ?? '' }}
      </p>

      <p
        v-if="succeeded"
        class="lede"
      >
        Approved. Taking you on…
      </p>
      <RouterLink
        v-else-if="spent"
        class="text-link"
        :to="{ name: 'log-in' }"
      >
        Go To Sign In
      </RouterLink>
      <p
        v-else-if="providerLabel === null && failure === null && !retrying"
        class="lede"
      >
        Checking this link…
      </p>
      <div
        v-else-if="providerLabel === null"
        class="form-actions"
      >
        <button
          type="button"
          class="button button-secondary"
          :aria-disabled="previewing ? 'true' : undefined"
          @click="retryPreview"
        >
          Try Again
        </button>
      </div>

      <form
        v-else
        @submit.prevent="approve"
      >
        <p class="lede">
          A {{ providerLabel }} account asked to sign in to the Grimoire account that uses this
          email address.
        </p>
        <p
          class="warning"
          data-testid="external-approval-warning"
        >
          Approving lets that {{ providerLabel }} account sign in as you. Approve only if you just
          tried to sign in with {{ providerLabel }} yourself.
        </p>
        <div class="form-actions">
          <button
            type="submit"
            class="button"
            :aria-disabled="pending ? 'true' : undefined"
          >
            Approve And Sign In
          </button>
        </div>
      </form>
    </template>
  </section>
</template>
