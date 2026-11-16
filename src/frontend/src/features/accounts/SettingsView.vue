<script setup lang="ts">
import { useQuery, useQueryClient } from '@tanstack/vue-query'
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'

import {
  accountLocales,
  externalStartAction,
  getAccountSettings,
  requestEmailChange,
  unlinkExternalIdentity,
  updateLocale,
  type AccountLocale,
  type AccountSettings,
  type ApiOutcome,
  type ApiProblem,
  type ExternalProvider,
  type LinkedIdentity,
} from '@/api'
import { announce } from '@/shared/announcer'
import { onRestoredFromCache, submitExternalStart } from '@/shared/externalStart'
import { useFocusRecovery } from '@/shared/focusRecovery'
import { signInRedirect } from '@/shared/returnNavigation'
import { currentSession, isRecentlyAuthenticated } from '@/shared/session'
import { useUnsavedWork } from '@/shared/unsavedWork'

import { settingsOutcomes, takeExternalOutcome, type ExternalOutcome } from './externalOutcome'
import { settingsQueryKey, takeSettingsNotice } from './settingsState'

const route = useRoute()
const router = useRouter()
const queryClient = useQueryClient()

const localeLabels: Readonly<Record<AccountLocale, string>> = {
  'en-US': 'English (United States)',
  'en-GB': 'English (United Kingdom)',
}

// Settings change only through this page, so a good read is never refetched behind the user's
// back (a focus refetch after the ten-minute window would throw them out mid-read). A failed read
// is stale at once, so the next visit asks again instead of showing the old failure.
const { data, isFetching, refetch } = useQuery({
  queryKey: settingsQueryKey,
  queryFn: ({ signal }) => getAccountSettings({ signal }),
  staleTime: (query) => (query.state.data?.ok === true ? Infinity : 0),
  refetchOnWindowFocus: false,
})

const settings = computed(() => (data.value?.ok === true ? data.value.data : null))
const loadProblem = computed(() => (data.value?.ok === false ? data.value.problem : null))

// A request still in flight when this view leaves (navigation, or a remount for a new user)
// must not act for it afterwards.
let unmounted = false
onBeforeUnmount(() => {
  unmounted = true
})

/** Leaves for reauthentication, back to this page. `unsaved` when a save was refused. */
async function reauthenticate(unsaved: boolean): Promise<void> {
  if (unmounted) {
    return
  }
  await router.replace(
    signInRedirect(router, route, unsaved ? 'reauthentication-required-unsaved' : 'reauthentication-required'),
  )
}

watch(
  loadProblem,
  (problem) => {
    if (problem?.kind === 'reauthentication-required') {
      void reauthenticate(false)
    }
  },
  { immediate: true },
)

const loadMessage = computed(() => {
  const problem = loadProblem.value
  if (problem === null) {
    return ''
  }
  switch (problem.kind) {
    case 'reauthentication-required':
      return 'For your security, sign in again to open your settings.'
    case 'identity-unavailable':
      return 'Settings are unavailable right now. Try again in a moment.'
    case 'rate-limited':
      return 'Too many requests. Wait a minute, then try again.'
    case 'network':
      return 'Grimoire could not reach the server. Check your connection and try again.'
    default:
      return 'Grimoire could not load your settings. Try again.'
  }
})
const canRetryLoad = computed(() => loadProblem.value !== null && loadProblem.value.kind !== 'reauthentication-required')

async function retryLoad(): Promise<void> {
  if (isFetching.value) {
    return
  }
  void announce('Loading your settings…')
  await refetch()
}

// A message left by another account page, such as a confirmed email change. Filled after mount,
// so the empty region is already in the accessibility tree when its text arrives.
//
// An external link outcome (`reason=external-…`) is shown once: it leaves the address at once, so
// neither a refresh nor a later return path repeats it, then arrives as a new message that takes
// focus, as the magic-link confirm page shows its failure, rather than through a live region that
// focus would announce a second time.
const pageNotice = ref('')
const outcome = ref<ExternalOutcome | null>(null)
const outcomeMessage = ref<HTMLElement | null>(null)
onMounted(async () => {
  const notice = takeSettingsNotice()
  const taken = await takeExternalOutcome(route, router, settingsOutcomes)
  await nextTick()
  pageNotice.value = notice ?? ''
  if (taken !== null && !unmounted) {
    outcome.value = taken
    await nextTick()
    outcomeMessage.value?.focus()
  }
})

// Each form edits its own draft against the value last loaded or saved.
const emailDraft = ref('')
const savedEmail = ref<string | null>(null)
const localeDraft = ref<AccountLocale>('en-US')
const savedLocale = ref<AccountLocale | null>(null)

watch(
  settings,
  (value: AccountSettings | null) => {
    if (value !== null && savedEmail.value === null) {
      emailDraft.value = value.email
      savedEmail.value = value.email
      localeDraft.value = value.locale
      savedLocale.value = value.locale
    }
  },
  { immediate: true },
)

const emailPending = ref(false)
const emailStatus = ref('')
const emailFormError = ref('')
const emailFieldError = ref('')
const emailInput = ref<HTMLInputElement | null>(null)

const localePending = ref(false)
const localeStatus = ref('')
const localeFormError = ref('')
const localeFieldError = ref('')
const localeSelect = ref<HTMLSelectElement | null>(null)

// A save the server refused because the session ended: session handling is about to leave this
// page, and the sign-in page must say nothing was saved even when the draft matches. A later
// successful save or a successful reread of settings clears it.
const refusedSave = ref(false)
watch(settings, (value) => {
  if (value !== null) {
    refusedSave.value = false
  }
})

// The identity being unlinked, or the provider whose link start is under way (by slug).
const unlinkPending = ref<string | null>(null)
const linkPending = ref<string | null>(null)
const identitiesStatus = ref('')
const identitiesError = ref('')
const identitiesHeading = ref<HTMLElement | null>(null)
onRestoredFromCache(() => {
  linkPending.value = null
})

// Session handling asks this before it leaves or remounts the page for a session or user change.
useUnsavedWork(
  () =>
    emailPending.value ||
    localePending.value ||
    unlinkPending.value !== null ||
    linkPending.value !== null ||
    refusedSave.value ||
    (savedEmail.value !== null && emailDraft.value.trim() !== savedEmail.value) ||
    (savedLocale.value !== null && localeDraft.value !== savedLocale.value),
)

const pageSection = ref<HTMLElement | null>(null)
const heading = ref<HTMLElement | null>(null)
// Try Again leaves with the problem it reports: keep focus on the page, at its heading.
useFocusRecovery(loadProblem, pageSection, heading)

function describe(problem: ApiProblem): string {
  switch (problem.kind) {
    case 'rate-limited':
      return problem.retryAfterSeconds === null
        ? 'Too many requests. Wait a minute, then try again.'
        : `Too many requests. Try again in ${String(problem.retryAfterSeconds)} seconds.`
    case 'identity-unavailable':
      return 'Settings are unavailable right now. Nothing was saved. Try again in a moment.'
    case 'antiforgery':
      return 'This page expired. Reload it, then try again.'
    case 'unauthenticated':
      return "You're no longer signed in, so nothing was saved."
    case 'network':
      return 'Grimoire could not reach the server. Check your connection and try again.'
    default:
      return 'Something went wrong, so nothing was saved. Try again.'
  }
}

/** The first validation message for `field`, matched without regard to case. */
function fieldMessage(problem: ApiProblem, field: string): string | null {
  if (problem.kind !== 'validation') {
    return null
  }
  const key = Object.keys(problem.errors).find((name) => name.toLowerCase() === field)
  return key === undefined ? null : (problem.errors[key]?.[0] ?? null)
}

type SaveFailure = { field: string } | { form: string } | null

/**
 * What a refused save shows: a field error, a form error, or nothing because the page is being
 * left. Session handling answers `principal-changed` (it remounts or leaves this page and says
 * nothing was saved) and `unauthenticated` (it goes to sign-in and says the same).
 */
function failure(problem: ApiProblem, field: string): SaveFailure {
  switch (problem.kind) {
    case 'principal-changed':
      return null
    case 'reauthentication-required':
      void reauthenticate(true)
      return null
    case 'unauthenticated':
      refusedSave.value = true
      return { form: describe(problem) }
  }
  const message = fieldMessage(problem, field)
  if (message !== null) {
    return { field: message }
  }
  return { form: describe(problem) }
}

async function save<T>(
  pending: { value: boolean },
  reset: () => void,
  busyMessage: string,
  call: () => Promise<ApiOutcome<T>>,
): Promise<ApiOutcome<T> | null> {
  if (pending.value) {
    return null
  }
  reset()
  pending.value = true
  void announce(busyMessage)
  try {
    const outcome = await call()
    return unmounted ? null : outcome
  } finally {
    pending.value = false
  }
}

async function submitEmail(): Promise<void> {
  const email = emailDraft.value.trim()
  const outcome = await save(
    emailPending,
    () => {
      emailStatus.value = ''
      emailFormError.value = ''
      emailFieldError.value = ''
    },
    'Sending a confirmation link…',
    () => requestEmailChange({ email }),
  )
  if (outcome === null) {
    return
  }
  if (outcome.ok) {
    // Nothing is waiting to be saved now; the change happens when the mailed link is confirmed.
    savedEmail.value = email
    refusedSave.value = false
    emailStatus.value = 'A link to confirm your email change has been sent to the new address.'
    return
  }
  const result = failure(outcome.problem, 'email')
  if (result !== null && 'field' in result) {
    emailFieldError.value = result.field
    await nextTick()
    emailInput.value?.focus()
  } else if (result !== null) {
    emailFormError.value = result.form
  }
}

async function submitLocale(): Promise<void> {
  const locale = localeDraft.value
  const outcome = await save(
    localePending,
    () => {
      localeStatus.value = ''
      localeFormError.value = ''
      localeFieldError.value = ''
    },
    'Saving your locale…',
    () => updateLocale({ locale }),
  )
  if (outcome === null) {
    return
  }
  if (outcome.ok) {
    savedLocale.value = locale
    refusedSave.value = false
    const current = settings.value
    if (current !== null) {
      queryClient.setQueryData(settingsQueryKey, { ok: true, data: { ...current, locale } })
    }
    localeStatus.value = 'Locale updated successfully.'
    return
  }
  const result = failure(outcome.problem, 'locale')
  if (result !== null && 'field' in result) {
    localeFieldError.value = result.field
    await nextTick()
    localeSelect.value?.focus()
  } else if (result !== null) {
    localeFormError.value = result.form
  }
}

/** Before a new link or unlink attempt: no earlier message, including a link outcome, stays beside its result. */
function clearIdentityMessages(): void {
  identitiesStatus.value = ''
  identitiesError.value = ''
  outcome.value = null
}

/** The settings read after `identity` is gone: it leaves the list, and its provider can be linked again. */
function withoutIdentity(current: AccountSettings, identity: LinkedIdentity): AccountSettings {
  const identities = current.identities.filter((candidate) => candidate.id !== identity.id)
  const session = currentSession.value
  const linked = new Set(identities.map((candidate) => candidate.provider))
  // Session status lists every configured provider; an unlinked provider that is no longer
  // configured is not offered again.
  const linkableProviders: readonly ExternalProvider[] =
    session?.ok === true
      ? session.data.providers.filter((provider) => !linked.has(provider.slug))
      : current.linkableProviders
  return { ...current, identities, linkableProviders }
}

function describeUnlink(problem: ApiProblem): string {
  switch (problem.kind) {
    case 'last-sign-in-method':
      return 'You must keep at least one sign-in method linked to your account.'
    case 'identity-unavailable':
      return 'Linked identities are unavailable right now. Nothing was changed. Try again in a moment.'
    case 'unauthenticated':
      return "You're no longer signed in, so nothing was changed."
    case 'rate-limited':
    case 'antiforgery':
    case 'network':
      return describe(problem)
    default:
      return 'The external identity could not be unlinked. Try again.'
  }
}

async function unlink(identity: LinkedIdentity): Promise<void> {
  if (unlinkPending.value !== null || linkPending.value !== null) {
    return
  }
  if (!window.confirm(`Unlink ${identity.label}? You will no longer be able to sign in with it.`)) {
    return
  }
  clearIdentityMessages()
  unlinkPending.value = identity.id
  void announce(`Unlinking ${identity.label}…`)
  let outcome: ApiOutcome<void>
  try {
    outcome = await unlinkExternalIdentity({ id: identity.id })
  } finally {
    unlinkPending.value = null
  }
  if (unmounted) {
    return
  }
  // Already gone (another tab unlinked it): the list catches up the same way.
  if (outcome.ok || outcome.problem.kind === 'not-found') {
    const current = settings.value
    if (current !== null) {
      queryClient.setQueryData(settingsQueryKey, { ok: true, data: withoutIdentity(current, identity) })
    }
    refusedSave.value = false
    identitiesStatus.value = 'The external identity was unlinked.'
    // The Unlink button left with its row: keep focus in the region, at its heading.
    await nextTick()
    identitiesHeading.value?.focus()
    return
  }
  const problem = outcome.problem
  if (problem.kind === 'principal-changed') {
    return
  }
  if (problem.kind === 'reauthentication-required') {
    void reauthenticate(true)
    return
  }
  if (problem.kind === 'unauthenticated') {
    refusedSave.value = true
  }
  identitiesError.value = describeUnlink(problem)
}

/**
 * Starts linking a provider: a form post to `/auth/{slug}/link`, which leaves for the provider.
 * The server also requires a sign-in from the last ten minutes; a closed window goes to
 * reauthentication first, back to this page.
 */
async function link(event: Event, provider: ExternalProvider): Promise<void> {
  if (unlinkPending.value !== null || linkPending.value !== null) {
    return
  }
  clearIdentityMessages()
  const session = currentSession.value
  if (session?.ok === true && session.data.authenticated && !isRecentlyAuthenticated(session.data)) {
    // Nothing was being saved: the start simply needs a fresh sign-in first.
    void reauthenticate(false)
    return
  }
  linkPending.value = provider.slug
  void announce(`Opening ${provider.label}…`)
  const started = await submitExternalStart(event.currentTarget as HTMLFormElement)
  if (unmounted || started) {
    // On its way to the provider: stay busy until the page leaves.
    return
  }
  linkPending.value = null
  identitiesError.value = `Linking ${provider.label} is unavailable right now. Try again in a moment.`
}
</script>

<template>
  <section
    ref="pageSection"
    class="settings-page"
    aria-labelledby="settings-title"
  >
    <p class="eyebrow">
      Account
    </p>
    <h1
      id="settings-title"
      ref="heading"
      tabindex="-1"
    >
      Account Settings
    </h1>
    <p class="lede">
      Manage your confirmed email address, display locale, and linked sign-in methods.
    </p>
    <p
      class="notice"
      role="status"
      data-testid="settings-notice"
    >
      {{ pageNotice }}
    </p>
    <p
      v-if="outcome"
      ref="outcomeMessage"
      class="notice"
      :class="{ 'notice-error': outcome.tone === 'alert' }"
      :role="outcome.tone"
      tabindex="-1"
      data-testid="settings-outcome"
    >
      {{ outcome.text }}
    </p>
    <p
      class="notice notice-error"
      role="alert"
      data-testid="settings-load-error"
    >
      {{ loadMessage }}
    </p>

    <div
      v-if="canRetryLoad"
      class="form-actions"
    >
      <button
        type="button"
        class="button button-secondary"
        :aria-disabled="isFetching ? 'true' : undefined"
        @click="retryLoad"
      >
        Try Again
      </button>
    </div>
    <p
      v-else-if="settings === null && loadProblem === null"
      class="lede"
    >
      Loading your settings…
    </p>

    <template v-if="settings !== null">
      <section
        class="settings-section"
        aria-labelledby="email-title"
      >
        <h2 id="email-title">
          Confirmed Email
        </h2>
        <p class="lede">
          Magic-link sign-in always uses this address. A new address takes effect when you open the
          confirmation link Grimoire sends to it.
        </p>
        <p
          class="notice"
          role="status"
          data-testid="email-status"
        >
          {{ emailStatus }}
        </p>
        <p
          class="notice notice-error"
          role="alert"
          data-testid="email-error"
        >
          {{ emailFormError }}
        </p>
        <form
          novalidate
          aria-labelledby="email-title"
          @submit.prevent="submitEmail"
        >
          <div class="field">
            <label for="settings-email">Email</label>
            <input
              id="settings-email"
              ref="emailInput"
              v-model="emailDraft"
              type="email"
              name="email"
              autocomplete="email"
              spellcheck="false"
              maxlength="160"
              required
              :aria-invalid="emailFieldError ? 'true' : undefined"
              :aria-describedby="emailFieldError ? 'settings-email-error' : undefined"
            >
            <p
              v-if="emailFieldError"
              id="settings-email-error"
              class="field-error"
            >
              {{ emailFieldError }}
            </p>
          </div>
          <div class="form-actions">
            <button
              type="submit"
              class="button"
              :aria-disabled="emailPending ? 'true' : undefined"
            >
              Change Email
            </button>
          </div>
        </form>
      </section>

      <section
        class="settings-section"
        aria-labelledby="locale-title"
      >
        <h2 id="locale-title">
          Display Locale
        </h2>
        <p class="lede">
          Dates and source currency follow this locale across the browser, the API, and account
          emails.
        </p>
        <p
          class="notice"
          role="status"
          data-testid="locale-status"
        >
          {{ localeStatus }}
        </p>
        <p
          class="notice notice-error"
          role="alert"
          data-testid="locale-error"
        >
          {{ localeFormError }}
        </p>
        <form
          novalidate
          aria-labelledby="locale-title"
          @submit.prevent="submitLocale"
        >
          <div class="field">
            <label for="settings-locale">Locale</label>
            <select
              id="settings-locale"
              ref="localeSelect"
              v-model="localeDraft"
              name="locale"
              :aria-invalid="localeFieldError ? 'true' : undefined"
              :aria-describedby="localeFieldError ? 'settings-locale-error' : undefined"
            >
              <option
                v-for="locale in accountLocales"
                :key="locale"
                :value="locale"
              >
                {{ localeLabels[locale] }}
              </option>
            </select>
            <p
              v-if="localeFieldError"
              id="settings-locale-error"
              class="field-error"
            >
              {{ localeFieldError }}
            </p>
          </div>
          <div class="form-actions">
            <button
              type="submit"
              class="button"
              :aria-disabled="localePending ? 'true' : undefined"
            >
              Save Locale
            </button>
          </div>
        </form>
      </section>

      <section
        class="settings-section"
        aria-labelledby="identities-title"
        data-testid="identities-region"
      >
        <h2
          id="identities-title"
          ref="identitiesHeading"
          tabindex="-1"
        >
          Linked Identities
        </h2>
        <p class="lede">
          Link an external OpenID Connect provider to sign in to this same account.
        </p>
        <p
          class="notice"
          role="status"
          data-testid="identities-status"
        >
          {{ identitiesStatus }}
        </p>
        <p
          class="notice notice-error"
          role="alert"
          data-testid="identities-error"
        >
          {{ identitiesError }}
        </p>

        <ul
          v-if="settings.identities.length > 0"
          class="choice-list identity-list"
          aria-label="Linked identities"
        >
          <li
            v-for="identity in settings.identities"
            :key="identity.id"
          >
            <div class="identity-summary">
              <p class="identity-name">
                {{ identity.label }}
              </p>
              <p class="identity-detail">
                {{ identity.email ?? 'No email shared by this provider' }}
              </p>
            </div>
            <button
              type="button"
              class="button button-secondary"
              :aria-disabled="unlinkPending !== null || linkPending !== null ? 'true' : undefined"
              @click="unlink(identity)"
            >
              Unlink {{ identity.label }}
            </button>
          </li>
        </ul>
        <p
          v-else
          class="lede"
        >
          No external identities are linked yet.
        </p>

        <template v-if="settings.linkableProviders.length > 0">
          <h3 id="linkable-title">
            Available Providers
          </h3>
          <ul
            class="choice-list identity-list"
            aria-labelledby="linkable-title"
          >
            <li
              v-for="provider in settings.linkableProviders"
              :key="provider.slug"
            >
              <p class="identity-name">
                {{ provider.label }}
              </p>
              <form
                method="post"
                :action="externalStartAction(provider.slug, 'link')"
                @submit.prevent="link($event, provider)"
              >
                <button
                  type="submit"
                  class="button"
                  :aria-disabled="unlinkPending !== null || linkPending !== null ? 'true' : undefined"
                >
                  Link {{ provider.label }}
                </button>
              </form>
            </li>
          </ul>
        </template>
        <p
          v-else-if="settings.identities.length === 0"
          class="lede"
        >
          No external sign-in providers are configured.
        </p>
      </section>
    </template>
  </section>
</template>
