<script setup lang="ts">
import { useQuery, useQueryClient } from '@tanstack/vue-query'
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'

import {
  accountLocales,
  getAccountSettings,
  requestEmailChange,
  updateLocale,
  type AccountLocale,
  type AccountSettings,
  type ApiOutcome,
  type ApiProblem,
} from '@/api'
import { announce } from '@/shared/announcer'
import { useFocusRecovery } from '@/shared/focusRecovery'
import { signInRedirect } from '@/shared/returnNavigation'
import { useUnsavedWork } from '@/shared/unsavedWork'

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
const pageNotice = ref('')
onMounted(async () => {
  const notice = takeSettingsNotice()
  await nextTick()
  pageNotice.value = notice ?? ''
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

// Session handling asks this before it leaves or remounts the page for a session or user change.
useUnsavedWork(
  () =>
    emailPending.value ||
    localePending.value ||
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

      <!-- Slice 5 fills this region with linked identities, link, and unlink; unlink recovers
           focus to its heading. -->
      <section
        class="settings-section"
        aria-labelledby="identities-title"
        data-testid="identities-region"
      >
        <h2
          id="identities-title"
          tabindex="-1"
        >
          Linked Identities
        </h2>
        <p class="lede">
          Linking external sign-in providers is not available in this build yet.
        </p>
      </section>
    </template>
  </section>
</template>
