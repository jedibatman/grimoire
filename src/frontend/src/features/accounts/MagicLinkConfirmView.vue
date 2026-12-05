<script setup lang="ts">
import { computed, ref } from 'vue'
import { RouterLink, useRouter } from 'vue-router'

import { consumeMagicLink, type ApiProblem } from '@/api'
import { announce } from '@/shared/announcer'
import { useFocusRecovery } from '@/shared/focusRecovery'
import { takeLinkToken } from '@/shared/linkTokenHolder'
import { notify } from '@/shared/notices'
import { followNext } from '@/shared/returnNavigation'
import { currentSession, resetSession } from '@/shared/session'

const router = useRouter()

// The view takes the token once. After a refresh or Back the holder is empty.
const token = takeLinkToken('magic-link')

// Signed in already, this link re-proves the account; it never extends how long the browser stays.
const reauthenticating = computed(
  () => currentSession.value?.ok === true && currentSession.value.data.authenticated,
)

// No choice is offered until session status resolves, so the remember choice never flashes for a
// signed-in browser that gets the single reauthentication button.
const sessionResolved = computed(() => currentSession.value !== undefined)

const pending = ref(false)
// Once a token is refused it cannot be submitted again from this page.
const spent = ref(false)
// Signed in: the page is on its way out, so it offers nothing more.
const succeeded = ref(false)
const failure = ref<string | null>(null)

const panel = ref<HTMLElement | null>(null)
const alert = ref<HTMLElement | null>(null)
useFocusRecovery(failure, panel, alert)

function describe(problem: ApiProblem): string {
  switch (problem.kind) {
    case 'invalid-link':
      return 'This link is invalid or it has expired. Request a new one.'
    case 'identity-unavailable':
      return 'Sign-in is unavailable right now. Try again in a moment.'
    case 'antiforgery':
      return 'This page expired before you confirmed. Request a new link.'
    case 'rate-limited':
      return 'Too many attempts. Wait a minute, then try again.'
    case 'network':
      return 'Grimoire could not reach the server. Check your connection and try again.'
    default:
      return 'Sign-in did not complete. Request a new link.'
  }
}

/** Problems that leave the token unspent, so the same page may try again. */
function retryable(problem: ApiProblem): boolean {
  return problem.kind === 'identity-unavailable' || problem.kind === 'network' || problem.kind === 'rate-limited'
}

async function confirm(remember: boolean): Promise<void> {
  if (token === null || pending.value || spent.value || succeeded.value) {
    return
  }
  pending.value = true
  failure.value = null
  void announce('Signing in…')
  try {
    const outcome = await consumeMagicLink({ token, remember })
    if (outcome.ok) {
      succeeded.value = true
      await resetSession()
      // After the reset, which clears the notices; lost when the return path is a full-page load.
      notify({ tone: 'success', text: 'You are signed in.' })
      await followNext(router, outcome.data.next)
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
    aria-labelledby="magic-link-title"
  >
    <p class="eyebrow">
      Access
    </p>
    <h1
      id="magic-link-title"
      tabindex="-1"
    >
      Confirm Sign-In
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
        :to="{ name: 'log-in' }"
      >
        Request A New Link
      </RouterLink>
    </template>

    <template v-else>
      <p
        v-if="failure"
        ref="alert"
        class="notice notice-error"
        role="alert"
        tabindex="-1"
      >
        {{ failure }}
      </p>
      <p
        v-if="succeeded"
        class="lede"
      >
        Signed in. Taking you on…
      </p>
      <RouterLink
        v-else-if="spent"
        class="text-link"
        :to="{ name: 'log-in' }"
      >
        Request A New Link
      </RouterLink>
      <p
        v-else-if="!sessionResolved"
        class="lede"
      >
        Checking whether this browser is signed in…
      </p>

      <form
        v-else
        @submit.prevent
      >
        <template v-if="reauthenticating">
          <p class="lede">
            Confirm that you opened this link to continue.
          </p>
          <div class="form-actions">
            <button
              type="button"
              class="button"
              :aria-disabled="pending ? 'true' : undefined"
              @click="confirm(false)"
            >
              Sign In
            </button>
          </div>
        </template>
        <template v-else>
          <p class="lede">
            Choose how long this browser stays signed in.
          </p>
          <div class="form-actions">
            <button
              type="button"
              class="button"
              :aria-disabled="pending ? 'true' : undefined"
              @click="confirm(true)"
            >
              Keep me signed in on this device
            </button>
            <button
              type="button"
              class="button button-secondary"
              :aria-disabled="pending ? 'true' : undefined"
              @click="confirm(false)"
            >
              Sign in only this time
            </button>
          </div>
        </template>
      </form>
    </template>
  </section>
</template>
