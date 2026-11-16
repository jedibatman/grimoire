<script setup lang="ts">
import { useQueryClient } from '@tanstack/vue-query'
import { computed, onBeforeUnmount, ref } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'

import { confirmEmailChange, type ApiProblem } from '@/api'
import { announce } from '@/shared/announcer'
import { useFocusRecovery } from '@/shared/focusRecovery'
import { takeLinkToken } from '@/shared/linkTokenHolder'
import { signInRedirect } from '@/shared/returnNavigation'
import { currentSession, refreshSession } from '@/shared/session'

import { leaveSettingsNotice, settingsQueryKey } from './settingsState'

const route = useRoute()
const router = useRouter()
const queryClient = useQueryClient()

// The view takes the token once. The session guard already sent a stale or anonymous browser to
// reauthentication. After a refresh or Back the holder is empty, and the page says to reopen the
// link from the email.
const token = takeLinkToken('email-change')

let unmounted = false
onBeforeUnmount(() => {
  unmounted = true
})

/**
 * Leaves for reauthentication, which returns to settings and asks the user to reopen the link.
 * The token is already out of the holder and is never consumed, so the link still works.
 */
async function reopenAfterSignIn(): Promise<void> {
  if (unmounted) {
    return
  }
  await router.replace(signInRedirect(router, route, 'reopen-link'))
}

const currentEmail = computed(() => {
  const session = currentSession.value
  return session?.ok === true && session.data.authenticated ? session.data.email : null
})

const pending = ref(false)
// Once a token is refused it cannot be submitted again from this page.
const spent = ref(false)
// Confirmed: the page is on its way to settings, so it offers nothing more.
const succeeded = ref(false)
const failure = ref<string | null>(null)

const panel = ref<HTMLElement | null>(null)
const alert = ref<HTMLElement | null>(null)
useFocusRecovery(failure, panel, alert)

function describe(problem: ApiProblem): string {
  switch (problem.kind) {
    case 'invalid-link':
      return 'Email change link is invalid or it has expired.'
    case 'identity-unavailable':
      return 'Email change is unavailable right now. Try again in a moment.'
    case 'rate-limited':
      return 'Too many attempts. Wait a minute, then try again.'
    case 'antiforgery':
      return 'This page expired before you confirmed. Reopen the link from your email.'
    case 'network':
      return 'Grimoire could not reach the server. Check your connection and try again.'
    default:
      return 'Your email change did not complete. Reopen the link from your email.'
  }
}

/** Problems that leave the token unspent, so the same page may try again. */
function retryable(problem: ApiProblem): boolean {
  return problem.kind === 'identity-unavailable' || problem.kind === 'network' || problem.kind === 'rate-limited'
}

async function confirm(): Promise<void> {
  if (token === null || pending.value || spent.value || succeeded.value) {
    return
  }
  pending.value = true
  failure.value = null
  void announce('Confirming your email change…')
  try {
    const outcome = await confirmEmailChange({ token })
    if (unmounted) {
      return
    }
    if (outcome.ok) {
      succeeded.value = true
      // Settings and session status both show the email; read them again.
      queryClient.removeQueries({ queryKey: settingsQueryKey })
      void refreshSession()
      leaveSettingsNotice('Email changed successfully.')
      await router.replace({ name: 'settings' })
      return
    }
    if (outcome.problem.kind === 'reauthentication-required' || outcome.problem.kind === 'unauthenticated') {
      // The ten-minute window closed, or the session ended, after this page opened.
      spent.value = true
      await reopenAfterSignIn()
      return
    }
    spent.value = !retryable(outcome.problem)
    failure.value = describe(outcome.problem)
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
    aria-labelledby="email-change-title"
  >
    <p class="eyebrow">
      Account
    </p>
    <h1
      id="email-change-title"
      tabindex="-1"
    >
      Confirm Email Change
    </h1>

    <template v-if="token === null">
      <p
        class="notice notice-error"
        role="alert"
      >
        This link is no longer available here. Reopen it from your email.
      </p>
      <RouterLink
        class="text-link"
        :to="{ name: 'settings' }"
      >
        Return To Settings
      </RouterLink>
    </template>

    <template v-else>
      <!-- In the tree from the start (an empty notice is only visually hidden), so the failure
           is announced when its text arrives; focus moves here when the button leaves. -->
      <p
        ref="alert"
        class="notice notice-error"
        role="alert"
        tabindex="-1"
        data-testid="email-change-error"
      >
        {{ failure ?? '' }}
      </p>
      <p
        v-if="succeeded"
        class="lede"
      >
        Email changed. Taking you to your settings…
      </p>
      <RouterLink
        v-else-if="spent"
        class="text-link"
        :to="{ name: 'settings' }"
      >
        Return To Settings
      </RouterLink>
      <form
        v-else
        @submit.prevent="confirm"
      >
        <p class="lede">
          Confirm that this account should use the address this link was sent to.
          <template v-if="currentEmail">
            Its current email is {{ currentEmail }}.
          </template>
        </p>
        <div class="form-actions">
          <button
            type="submit"
            class="button"
            :aria-disabled="pending ? 'true' : undefined"
          >
            Confirm Email Change
          </button>
        </div>
      </form>
    </template>
  </section>
</template>
