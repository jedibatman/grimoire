<script setup lang="ts">
import { useQueryClient } from '@tanstack/vue-query'
import { nextTick, ref, useTemplateRef } from 'vue'
import { useRouter } from 'vue-router'

import {
  lookupProductAccess,
  updateProductAccess,
  type AdminProblem,
  type ProductAccessField,
  type ProductAccessSubject,
  type ProductTier,
} from '@/api'
import { notify } from '@/shared/notices'
import { currentSession, refreshSession } from '@/shared/session'

import AdminStateBadge from './AdminStateBadge.vue'
import {
  adminStateCopy,
  adminStateLabel,
  adminStateOptions,
  capabilitiesCopy,
  emailTooLongCopy,
  lookupFailedCopy,
  lookupInvalidCopy,
  lookupMissingCopy,
  lookupSuccessCopy,
  productTierLabel,
  productTierOptions,
  selfDemotionCopy,
  updateFailedCopy,
  updateInvalidCopy,
  updateMissingCopy,
  updateSuccessCopy,
} from './analyticsPresentation'
import { handledElsewhere, useOutcomeMessages } from './outcomes'
import { adminQueryKeys } from './queries'

const props = defineProps<{
  /** The console's `403` handling: true when it took the problem. */
  deny: (problem: AdminProblem) => boolean
}>()

const router = useRouter()
const queryClient = useQueryClient()
const messages = useOutcomeMessages()
const { status: statusMessage, alert: alertMessage, report } = messages

const email = ref('')
const subject = ref<ProductAccessSubject | null>(null)
const productTier = ref<ProductTier>('free')
const isAdministrator = ref(false)
const errors = ref<Partial<Record<ProductAccessField, readonly string[]>>>({})
/** One request at a time from this section. */
const busy = ref<'lookup' | 'update' | null>(null)

const emailInput = useTemplateRef<HTMLInputElement>('emailInput')
const tierSelect = useTemplateRef<HTMLSelectElement>('tierSelect')
const adminSelect = useTemplateRef<HTMLSelectElement>('adminSelect')

function fieldErrors(field: ProductAccessField): string {
  return (errors.value[field] ?? []).join(' ')
}

function showSubject(next: ProductAccessSubject): void {
  subject.value = {
    userId: next.userId,
    email: next.email,
    productTier: next.productTier,
    capabilities: [...next.capabilities],
    isAdministrator: next.isAdministrator,
  }
  // A tier the console does not offer shows as Free, as its label does.
  productTier.value = next.productTier === 'premium' ? 'premium' : 'free'
  isAdministrator.value = next.isAdministrator
}

async function focus(element: Readonly<{ value: HTMLElement | null }>): Promise<void> {
  await nextTick()
  element.value?.focus()
}

/** The problems no section handles: a `403` (the console leaves), and session-owned problems. */
function handledByOthers(problem: AdminProblem): boolean {
  return props.deny(problem) || handledElsewhere(problem)
}

async function lookup(): Promise<void> {
  if (busy.value !== null) {
    return
  }
  const typed = email.value
  busy.value = 'lookup'
  errors.value = {}
  try {
    const outcome = await lookupProductAccess(typed)
    if (messages.isUnmounted()) {
      return
    }
    if (outcome.ok) {
      showSubject(outcome.data)
      email.value = outcome.data.email
      void report('status', lookupSuccessCopy(outcome.data.email))
      return
    }
    const problem = outcome.problem
    if (handledByOthers(problem)) {
      return
    }
    subject.value = null
    if (problem.kind === 'validation' || problem.kind === 'payload-too-large') {
      const messagesForEmail = problem.kind === 'validation' ? (problem.errors['email'] ?? []) : [emailTooLongCopy]
      errors.value = { email: messagesForEmail.length > 0 ? messagesForEmail : ['is invalid'] }
      void report('alert', lookupInvalidCopy)
      await focus(emailInput)
    } else if (problem.kind === 'not-found') {
      const missing = lookupMissingCopy(typed.trim().toLowerCase())
      errors.value = { email: [missing] }
      void report('alert', missing)
      await focus(emailInput)
    } else {
      void report('alert', lookupFailedCopy)
    }
  } finally {
    busy.value = null
  }
}

/**
 * The caller removed their own administrator status: drop every admin read, leave for home, say
 * why there, and recheck session status so the header drops its Admin link. Leaving first keeps
 * the recheck from also announcing the generic administrator denial.
 */
async function closeConsole(updatedEmail: string): Promise<void> {
  queryClient.removeQueries({ queryKey: adminQueryKeys.all })
  if (!messages.isUnmounted()) {
    await router.replace({ name: 'home' })
    notify({ tone: 'success', text: selfDemotionCopy(updatedEmail), stays: true })
  }
  void refreshSession()
}

function isSignedInUser(userId: string): boolean {
  const session = currentSession.value
  return session?.ok === true && session.data.authenticated && session.data.userId === userId
}

async function save(): Promise<void> {
  const account = subject.value
  if (busy.value !== null || account === null) {
    return
  }
  busy.value = 'update'
  errors.value = {}
  try {
    const outcome = await updateProductAccess(account.userId, {
      productTier: productTier.value,
      isAdministrator: isAdministrator.value,
    })
    if (outcome.ok) {
      if (outcome.data.actorAdministratorRemoved) {
        await closeConsole(outcome.data.email)
        return
      }
      if (isSignedInUser(outcome.data.userId)) {
        // The caller changed their own tier: the session status carries the capability flag.
        void refreshSession()
      }
      if (messages.isUnmounted()) {
        return
      }
      showSubject(outcome.data)
      email.value = outcome.data.email
      void report('status', updateSuccessCopy(outcome.data.email))
      return
    }
    if (messages.isUnmounted()) {
      return
    }
    const problem = outcome.problem
    if (handledByOthers(problem)) {
      return
    }
    if (problem.kind === 'validation') {
      const tierErrors = problem.errors['productTier'] ?? []
      const adminErrors = problem.errors['isAdministrator'] ?? []
      errors.value = {
        ...(tierErrors.length > 0 ? { productTier: tierErrors } : {}),
        ...(adminErrors.length > 0 ? { isAdministrator: adminErrors } : {}),
      }
      void report('alert', updateInvalidCopy)
      await focus(tierErrors.length > 0 ? tierSelect : adminSelect)
    } else if (problem.kind === 'not-found') {
      subject.value = null
      const missing = updateMissingCopy(account.email)
      errors.value = { email: [missing] }
      void report('alert', missing)
      await focus(emailInput)
    } else {
      void report('alert', updateFailedCopy)
    }
  } finally {
    busy.value = null
  }
}
</script>

<template>
  <section
    class="access-section"
    aria-labelledby="admin-product-access-title"
    data-testid="admin-section-product-access"
  >
    <p class="eyebrow">
      Product Access
    </p>
    <h2 id="admin-product-access-title">
      Capabilities and Tiers
    </h2>
    <p class="section-lede">
      Look up a user by email to inspect their persisted tier, derived capabilities, and internal
      admin state, then apply today's free-versus-premium and admin updates from the browser.
    </p>
    <div
      class="notice"
      role="status"
      data-testid="admin-product-access-outcome"
    >
      {{ statusMessage }}
    </div>
    <div
      class="notice notice-error"
      role="alert"
      data-testid="admin-product-access-alert"
    >
      {{ alertMessage }}
    </div>

    <div class="access-grid">
      <section
        class="access-card"
        aria-labelledby="admin-product-access-lookup-title"
      >
        <h3 id="admin-product-access-lookup-title">
          Lookup User
        </h3>
        <p class="card-copy">
          Search by canonical email. The lookup normalizes whitespace and casing before loading the
          account.
        </p>
        <form
          novalidate
          @submit.prevent="lookup"
        >
          <div class="field">
            <label for="admin-product-access-email">User email</label>
            <input
              id="admin-product-access-email"
              ref="emailInput"
              v-model="email"
              type="email"
              autocomplete="off"
              spellcheck="false"
              :aria-invalid="fieldErrors('email') ? 'true' : undefined"
              :aria-describedby="fieldErrors('email') ? 'admin-product-access-email-error' : undefined"
            >
            <p
              v-if="fieldErrors('email')"
              id="admin-product-access-email-error"
              class="field-error"
            >
              {{ fieldErrors('email') }}
            </p>
          </div>
          <div class="form-actions">
            <button
              type="submit"
              class="button"
              :aria-disabled="busy !== null ? 'true' : undefined"
              :aria-busy="busy === 'lookup' ? 'true' : undefined"
            >
              {{ busy === 'lookup' ? 'Loading…' : 'Load Product Access' }}
            </button>
          </div>
        </form>
      </section>

      <div class="access-card">
        <p
          v-if="subject === null"
          class="empty-copy"
          data-testid="admin-product-access-empty"
        >
          Load a user to inspect their current tier, capabilities, and internal admin state.
        </p>
        <div
          v-else
          data-testid="admin-product-access-subject"
        >
          <h3
            id="admin-product-access-subject-title"
            class="subject-email"
          >
            {{ subject.email }}
          </h3>
          <p class="card-copy">
            Access set by an operator. There is no billing, plan history, or self-service
            checkout.
          </p>
          <div class="badges">
            <AdminStateBadge
              :tone="subject.productTier === 'premium' ? 'info' : 'neutral'"
              :label="productTierLabel(subject.productTier)"
            />
            <AdminStateBadge
              :tone="subject.isAdministrator ? 'info' : 'neutral'"
              :label="adminStateLabel(subject.isAdministrator)"
            />
          </div>
          <dl class="fact-list">
            <div>
              <dt>Tier</dt>
              <dd>{{ productTierLabel(subject.productTier) }}</dd>
            </div>
            <div>
              <dt>Capabilities</dt>
              <dd>{{ capabilitiesCopy(subject) }}</dd>
            </div>
            <div>
              <dt>Internal admin</dt>
              <dd>{{ adminStateCopy(subject.isAdministrator) }}</dd>
            </div>
          </dl>

          <form
            novalidate
            aria-labelledby="admin-product-access-subject-title"
            @submit.prevent="save"
          >
            <div class="field">
              <label for="admin-product-access-tier">Product tier</label>
              <select
                id="admin-product-access-tier"
                ref="tierSelect"
                v-model="productTier"
                :aria-invalid="fieldErrors('productTier') ? 'true' : undefined"
                :aria-describedby="fieldErrors('productTier') ? 'admin-product-access-tier-error' : undefined"
              >
                <option
                  v-for="option in productTierOptions"
                  :key="option.value"
                  :value="option.value"
                >
                  {{ option.label }}
                </option>
              </select>
              <p
                v-if="fieldErrors('productTier')"
                id="admin-product-access-tier-error"
                class="field-error"
              >
                {{ fieldErrors('productTier') }}
              </p>
            </div>
            <div class="field">
              <label for="admin-product-access-admin">Internal admin</label>
              <select
                id="admin-product-access-admin"
                ref="adminSelect"
                v-model="isAdministrator"
                :aria-invalid="fieldErrors('isAdministrator') ? 'true' : undefined"
                :aria-describedby="fieldErrors('isAdministrator') ? 'admin-product-access-admin-error' : undefined"
              >
                <option
                  v-for="option in adminStateOptions"
                  :key="option.label"
                  :value="option.value"
                >
                  {{ option.label }}
                </option>
              </select>
              <p
                v-if="fieldErrors('isAdministrator')"
                id="admin-product-access-admin-error"
                class="field-error"
              >
                {{ fieldErrors('isAdministrator') }}
              </p>
            </div>
            <p class="card-copy">
              Sets the account's free or premium tier and its internal administrator access. When
              this page can't be used, the <code>grant-analytics</code> one-shot mode grants premium.
            </p>
            <div class="form-actions">
              <button
                type="submit"
                class="button"
                :aria-disabled="busy !== null ? 'true' : undefined"
                :aria-busy="busy === 'update' ? 'true' : undefined"
              >
                {{ busy === 'update' ? 'Saving…' : 'Save Product Access' }}
              </button>
            </div>
          </form>
        </div>
      </div>
    </div>
  </section>
</template>

<style scoped>
.access-section {
  margin-top: var(--space-section-lg);
  padding-top: var(--space-xxl);
  border-top: 1px solid var(--border);
}

.section-lede,
.card-copy {
  max-width: 62ch;
  color: var(--muted);
  line-height: var(--leading-body);
}

.access-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 20rem), 1fr));
  gap: var(--space-lg);
  margin-top: var(--space-lg);
}

.access-card {
  min-width: 0;
  padding: var(--space-lg);
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  background: var(--surface);
}

.access-card h3 {
  margin-top: 0;
}

.subject-email {
  overflow-wrap: anywhere;
}

.access-card input,
.access-card select {
  width: 100%;
}

.access-card .field:first-child {
  margin-top: var(--space-lg);
}

.badges {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-sm);
}

.fact-list {
  display: grid;
  gap: var(--space-md);
  margin: var(--space-lg) 0 0;
}

.fact-list dt {
  color: var(--muted);
  font-size: var(--type-xs);
  letter-spacing: var(--tracking-caps);
  text-transform: uppercase;
}

.fact-list dd {
  margin: var(--space-xxs) 0 0;
  color: var(--text-strong);
  line-height: var(--leading-snug);
}

.empty-copy {
  margin: 0;
  color: var(--muted);
  line-height: var(--leading-body);
}
</style>
