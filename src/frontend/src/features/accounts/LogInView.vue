<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'

import { requestAccess, type ApiProblem } from '@/api'
import { announce } from '@/shared/announcer'
import { returnUrlQuery, type SignInReason } from '@/shared/returnNavigation'
import { currentSession } from '@/shared/session'

const route = useRoute()
const router = useRouter()

// Nothing is offered until session status resolves, so a signed-in browser never sees the
// anonymous form first. A session problem counts as resolved: the anonymous form is the fallback.
const sessionResolved = computed(() => currentSession.value !== undefined)

// Signed in already: this page re-proves control of the account's own email.
const reauthenticating = computed(
  () => currentSession.value?.ok === true && currentSession.value.data.authenticated,
)
/** The account's own email, shown read-only; null when unknown, so the field stays editable. */
const accountEmail = computed(() => {
  const session = currentSession.value
  return session?.ok === true && session.data.authenticated && session.data.email ? session.data.email : null
})

const heading = computed(() => {
  if (!sessionResolved.value) {
    return 'Checking Your Session'
  }
  return reauthenticating.value ? 'Confirm It Is You' : 'Sign In Or Create Your Account'
})

const reasonMessages: Readonly<Record<SignInReason, string>> = {
  'sign-in-required': 'Sign in to open that page.',
  'session-expired': 'Your session ended. Sign in again to continue.',
  'session-expired-unsaved': 'Your session ended, so nothing was saved. Sign in again to continue.',
  'reauthentication-required': 'For your security, sign in again to continue.',
  'reauthentication-required-unsaved':
    'For your security, sign in again to continue. Nothing was saved, so make your change again afterward.',
  'reopen-link': 'Sign in again, then reopen the link from your email.',
}

// Filled after mount, so the region is already in the accessibility tree (an empty notice is
// visually hidden, not `display: none`) when its text arrives, and the reason is announced.
const reasonMessage = ref('')
onMounted(async () => {
  const reason = route.query['reason']
  await nextTick()
  reasonMessage.value =
    typeof reason === 'string' && Object.hasOwn(reasonMessages, reason)
      ? (reasonMessages[reason as SignInReason] ?? '')
      : ''
})

const typedEmail = ref('')
const email = computed({
  get: () => accountEmail.value ?? typedEmail.value,
  set: (value: string) => {
    typedEmail.value = value
  },
})

const pending = ref(false)
const fieldError = ref('')
const formError = ref('')

// A request still in flight when this view leaves (navigation, or a remount for a new user)
// must not act for it afterwards.
let unmounted = false
onBeforeUnmount(() => {
  unmounted = true
})

function returnUrl(): { returnUrl?: string } {
  const value = route.query['returnUrl']
  return typeof value === 'string' ? returnUrlQuery(router, value) : {}
}

function describe(problem: ApiProblem): string {
  switch (problem.kind) {
    case 'rate-limited':
      return problem.retryAfterSeconds === null
        ? 'Too many sign-in requests. Wait a minute, then try again.'
        : `Too many sign-in requests. Try again in ${String(problem.retryAfterSeconds)} seconds.`
    case 'identity-unavailable':
      return 'Sign-in is unavailable right now. Try again in a moment.'
    case 'antiforgery':
      return 'This page expired. Reload it, then try again.'
    case 'network':
      return 'Grimoire could not reach the server. Check your connection and try again.'
    default:
      return 'Something went wrong. Try again.'
  }
}

async function submit(): Promise<void> {
  if (pending.value) {
    return
  }
  fieldError.value = ''
  formError.value = ''
  pending.value = true
  void announce('Sending your sign-in link…')
  try {
    const query = returnUrl()
    const outcome = await requestAccess({ email: email.value.trim(), returnUrl: query.returnUrl ?? null })
    if (unmounted) {
      return
    }
    if (outcome.ok) {
      await router.push({ name: 'check-email', query })
      return
    }
    if (outcome.problem.kind === 'principal-changed') {
      // Session handling remounts this view and announces that nothing was saved.
      return
    }
    if (outcome.problem.kind === 'validation' && outcome.problem.errors['email']?.[0] !== undefined) {
      fieldError.value = outcome.problem.errors['email'][0]
      await nextTick()
      document.getElementById('access-email')?.focus()
      return
    }
    formError.value = describe(outcome.problem)
  } finally {
    pending.value = false
  }
}
</script>

<template>
  <section
    class="content-panel"
    aria-labelledby="log-in-title"
  >
    <p class="eyebrow">
      Access
    </p>
    <h1
      id="log-in-title"
      tabindex="-1"
    >
      {{ heading }}
    </h1>
    <p
      class="notice"
      role="status"
    >
      {{ reasonMessage }}
    </p>

    <p
      v-if="!sessionResolved"
      class="lede"
    >
      Checking whether this browser is signed in…
    </p>

    <template v-else>
      <p class="lede">
        <template v-if="reauthenticating">
          Grimoire will send a sign-in link to your account email. Open it in this browser to
          continue.
        </template>
        <template v-else>
          Enter your email and Grimoire will send you a sign-in link. The same link works for a new
          account and an existing one.
        </template>
      </p>

      <p
        class="notice notice-error"
        role="alert"
      >
        {{ formError }}
      </p>

      <form
        novalidate
        aria-labelledby="log-in-title"
        @submit.prevent="submit"
      >
        <div class="field">
          <label for="access-email">Email</label>
          <input
            id="access-email"
            v-model="email"
            type="email"
            name="email"
            autocomplete="username"
            spellcheck="false"
            maxlength="160"
            required
            :readonly="accountEmail !== null"
            :aria-invalid="fieldError ? 'true' : undefined"
            :aria-describedby="fieldError ? 'access-email-error' : undefined"
          >
          <p
            v-if="fieldError"
            id="access-email-error"
            class="field-error"
          >
            {{ fieldError }}
          </p>
        </div>
        <div class="form-actions">
          <button
            type="submit"
            class="button"
            :aria-disabled="pending ? 'true' : undefined"
          >
            Email Me A Sign-In Link
          </button>
        </div>
      </form>
    </template>
  </section>
</template>
