<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'

import {
  authorizationContinuePath,
  externalStartAction,
  requestAccess,
  type AccountProvider,
  type ApiProblem,
} from '@/api'
import { announce } from '@/shared/announcer'
import { onRestoredFromCache, submitExternalStart } from '@/shared/externalStart'
import { returnUrlQuery, type SignInReason } from '@/shared/returnNavigation'
import { currentSession } from '@/shared/session'

import { signInOutcomes, takeExternalOutcome, type ExternalOutcome } from './externalOutcome'

const route = useRoute()
const router = useRouter()

// Nothing is offered until session status resolves, so a signed-in browser never sees the
// anonymous form first. A session problem counts as resolved: the anonymous form is the fallback.
const sessionResolved = computed(() => currentSession.value !== undefined)

/**
 * Opened by the authorization endpoint (`continue=authorize`), which kept the client's request in
 * its own cookie. Every sign-in from here returns to the resume path, which reads that cookie and
 * re-sends the request; this copy wins over the reauthentication copy, as in Phoenix. A return
 * path of exactly the resume path means the same, so any page that keeps `returnUrl` keeps the
 * mode.
 */
const continuingAuthorization = computed(
  () => route.query['continue'] === 'authorize' || route.query['returnUrl'] === authorizationContinuePath,
)

// Signed in already: this page re-proves control of the account's own email.
const reauthenticating = computed(
  () => currentSession.value?.ok === true && currentSession.value.data.authenticated,
)
/** The account's own email, shown read-only; null when unknown, so the field stays editable. */
const accountEmail = computed(() => {
  const session = currentSession.value
  return session?.ok === true && session.data.authenticated && session.data.email ? session.data.email : null
})

/**
 * External providers offered for sign-in: none while reauthenticating, which re-proves the
 * account's own email, and none when the session status is unknown or a problem. No provider is
 * configured by default.
 */
const providers = computed<readonly AccountProvider[]>(() => {
  const session = currentSession.value
  return session?.ok === true && !session.data.authenticated ? session.data.providers : []
})

const heading = computed(() => {
  if (!sessionResolved.value) {
    return 'Checking Your Session'
  }
  if (continuingAuthorization.value) {
    return 'Continue Authorization'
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
//
// An external sign-in outcome (`reason=external-…`) is shown once: it leaves the address at once,
// then arrives as a new message that takes focus, as the magic-link confirm page shows its
// failure, rather than through a live region that focus would announce a second time.
const reasonMessage = ref('')
const outcome = ref<ExternalOutcome | null>(null)
const outcomeMessage = ref<HTMLElement | null>(null)
onMounted(async () => {
  const reason = route.query['reason']
  const taken = await takeExternalOutcome(route, router, signInOutcomes)
  if (taken !== null) {
    outcome.value = taken
    await nextTick()
    outcomeMessage.value?.focus()
    return
  }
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

// The provider whose start is under way; the page leaves for the provider when it succeeds.
const providerPending = ref<string | null>(null)
onRestoredFromCache(() => {
  providerPending.value = null
})

async function startProvider(event: Event, provider: AccountProvider): Promise<void> {
  if (providerPending.value !== null || pending.value) {
    return
  }
  // A new attempt: an earlier external outcome no longer describes the page.
  outcome.value = null
  formError.value = ''
  providerPending.value = provider.slug
  void announce(`Opening ${provider.label}…`)
  const query = returnUrl()
  const started = await submitExternalStart(
    event.currentTarget as HTMLFormElement,
    query.returnUrl === undefined ? {} : { returnUrl: query.returnUrl },
  )
  if (unmounted || started) {
    // On its way to the provider: stay busy until the page leaves.
    return
  }
  providerPending.value = null
  formError.value = `Sign-in with ${provider.label} is unavailable right now. Try again in a moment.`
}

/**
 * Where sign-in returns: the authorization resume path while continuing an authorization (any
 * `returnUrl` is ignored then), otherwise a safe `returnUrl` from the address.
 */
function returnUrl(): { returnUrl?: string } {
  if (continuingAuthorization.value) {
    return { returnUrl: authorizationContinuePath }
  }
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
  if (pending.value || providerPending.value !== null) {
    return
  }
  outcome.value = null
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
      data-testid="sign-in-reason"
    >
      {{ reasonMessage }}
    </p>
    <p
      v-if="outcome"
      ref="outcomeMessage"
      class="notice"
      :class="{ 'notice-error': outcome.tone === 'alert' }"
      :role="outcome.tone"
      tabindex="-1"
      data-testid="sign-in-outcome"
    >
      {{ outcome.text }}
    </p>
    <!-- The page's one live alert, in the tree from the start: access-request and provider-start
         failures. -->
    <p
      class="notice notice-error"
      role="alert"
      data-testid="access-error"
    >
      {{ formError }}
    </p>

    <p
      v-if="!sessionResolved"
      class="lede"
    >
      Checking whether this browser is signed in…
    </p>

    <template v-else>
      <p class="lede">
        <template v-if="continuingAuthorization && reauthenticating">
          An application asked you to sign in again. Grimoire will send a sign-in link to your
          account email. Open it in this browser to continue the authorization.
        </template>
        <template v-else-if="continuingAuthorization">
          Sign in to continue the authorization an application asked for. Enter your email and
          Grimoire will send you a sign-in link. Open it in this browser to continue.
        </template>
        <template v-else-if="reauthenticating">
          Grimoire will send a sign-in link to your account email. Open it in this browser to
          continue.
        </template>
        <template v-else>
          Enter your email and Grimoire will send you a sign-in link. The same link works for a new
          account and an existing one.
        </template>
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

      <section
        v-if="!reauthenticating && providers.length > 0"
        class="provider-choices"
        aria-labelledby="provider-choices-title"
        data-testid="provider-choices"
      >
        <h2 id="provider-choices-title">
          Or Use Another Provider
        </h2>
        <p class="lede">
          If the provider returns a verified email that already belongs to a Grimoire account,
          Grimoire emails that account an approval link instead of signing you in.
        </p>
        <ul class="choice-list">
          <li
            v-for="provider in providers"
            :key="provider.slug"
          >
            <form
              method="post"
              :action="externalStartAction(provider.slug, 'sign-in', { continueAuthorization: continuingAuthorization })"
              @submit.prevent="startProvider($event, provider)"
            >
              <button
                type="submit"
                class="button button-secondary"
                :aria-disabled="providerPending !== null ? 'true' : undefined"
              >
                Continue With {{ provider.label }}
              </button>
            </form>
          </li>
        </ul>
      </section>
    </template>
  </section>
</template>
