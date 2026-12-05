<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, nextTick, ref, useTemplateRef, watch } from 'vue'
import { RouterLink } from 'vue-router'

import {
  enqueueCatalogImport,
  enqueuePricingRefresh,
  type AdminCatalogImport,
  type AdminImportField,
  type AdminProblem,
} from '@/api'
import { useFocusRecovery } from '@/shared/focusRecovery'

import AdminConfirmDialog from './AdminConfirmDialog.vue'
import AdminJobList from './AdminJobList.vue'
import AdminProductAccessSection from './AdminProductAccessSection.vue'
import AdminStateBadge from './AdminStateBadge.vue'
import AdminUsageSection from './AdminUsageSection.vue'
import { handledElsewhere, useJobActions, useOutcomeMessages, useUnconfirmedSignOut } from './outcomes'
import {
  decisionLabel,
  decisionTone,
  enqueueFailureCopy,
  enqueueSuccessCopy,
  failureDetailCopy,
  formatInstant,
  freshnessLabel,
  freshnessTone,
  linkedJobCopy,
  linkedJobId,
  moreFailuresCopy,
  observedBulkCopy,
  observedSetsCopy,
  openFailureCopy,
  pricingEnqueueCopy,
  pricingEnqueueSuccessCopy,
  pricingStatusCopy,
  pricingUnavailableCopy,
  queueCopy,
  refreshHealthSuccessCopy,
  signalKeysCopy,
  snapshotStatusCopy,
  type CatalogEnqueue,
} from './presentation'
import { adminConsoleQuery, useAdministratorDenial } from './queries'

const { data, isError, isFetching, refetch } = useQuery(adminConsoleQuery())
const deny = useAdministratorDenial()
const messages = useOutcomeMessages()
const { status: statusMessage, alert: alertMessage, report } = messages

/** Set by a `403`: nothing from the console stays on screen while session handling leaves. */
const denied = ref(false)
function denyIfForbidden(problem: AdminProblem): boolean {
  if (deny(problem)) {
    denied.value = true
    return true
  }
  return false
}

const consoleState = computed(() => (denied.value || data.value?.ok !== true ? null : data.value.data))
const loadProblem = computed<AdminProblem | null>(() => (data.value?.ok === false ? data.value.problem : null))
const loading = computed(() => !denied.value && data.value === undefined && !isError.value)
/** A `401` the session recheck did not confirm as a sign-out: shown as a failure, not left blank. */
const unconfirmedSignOut = useUnconfirmedSignOut(loadProblem)
const failed = computed(
  () =>
    !denied.value &&
    (isError.value ||
      (loadProblem.value !== null && (!handledElsewhere(loadProblem.value) || unconfirmedSignOut.value))),
)

watch(loadProblem, (problem) => {
  if (problem !== null) {
    denyIfForbidden(problem)
  }
})

const refreshHealth = computed(() => consoleState.value?.refreshHealth ?? null)
const cardData = computed(() => consoleState.value?.cardData ?? null)
const pricing = computed(() => consoleState.value?.pricing ?? null)
const signalEvidence = computed(() => cardData.value?.value?.signalEvidence ?? null)

const dialog = useTemplateRef<InstanceType<typeof AdminConfirmDialog>>('dialog')
const jobs = useJobActions({ dialog, report, deny: denyIfForbidden, reread: () => refetch(), isUnmounted: messages.isUnmounted })

/** One request at a time from this view. */
const enqueueing = ref(false)
const busy = computed(() => enqueueing.value || jobs.busy.value)

/** A click while the console is already reading is ignored, rather than restarting the `POST`. */
async function reload(): Promise<void> {
  if (isFetching.value) {
    return
  }
  await refetch()
}

// Pricing.

const pricingReady = computed(() => pricing.value?.value?.catalogReady === true)
const pricingCopy = computed(() =>
  pricing.value === null || pricing.value.degraded ? pricingUnavailableCopy : pricingEnqueueCopy(pricingReady.value),
)

async function queuePricing(): Promise<void> {
  if (busy.value || !pricingReady.value) {
    return
  }
  enqueueing.value = true
  try {
    const outcome = await enqueuePricingRefresh()
    if (messages.isUnmounted()) {
      return
    }
    if (outcome.ok) {
      void report('status', pricingEnqueueSuccessCopy(outcome.data))
    } else if (denyIfForbidden(outcome.problem) || handledElsewhere(outcome.problem)) {
      return
    } else if (outcome.problem.kind === 'catalog-not-ready') {
      void report('alert', pricingEnqueueCopy(false))
    } else {
      void report('alert', 'Pricing refresh could not be queued right now.')
    }
    await refetch()
  } finally {
    enqueueing.value = false
  }
}

// Card data: snapshot refresh, seed refresh, and the local snapshot import form.

const fromFile = ref('')
const setsFromFile = ref('')
const importErrors = ref<Partial<Record<AdminImportField, readonly string[]>>>({})
const fromFileInput = useTemplateRef<HTMLInputElement>('fromFileInput')
const setsFromFileInput = useTemplateRef<HTMLInputElement>('setsFromFileInput')
const importSubmit = useTemplateRef<HTMLButtonElement>('importSubmit')
const importFailedCopy = 'Local snapshot import could not be queued. Fix the highlighted file-path errors and try again.'
/** A `413`: the body was over the server's limit, which only long file paths can reach. */
const pathsTooLongCopy = 'The file paths are too long.'

function fieldErrors(field: AdminImportField): string {
  return (importErrors.value[field] ?? []).join(' ')
}
const hasImportErrors = computed(() => Object.values(importErrors.value).some((errors) => errors.length > 0))

function validationErrors(problem: AdminProblem): Partial<Record<AdminImportField, readonly string[]>> {
  if (problem.kind !== 'validation') {
    return {}
  }
  const { sourceKind, fromFile: cards, setsFromFile: sets } = problem.errors
  return {
    ...(sourceKind?.length ? { sourceKind } : {}),
    ...(cards?.length ? { fromFile: cards } : {}),
    ...(sets?.length ? { setsFromFile: sets } : {}),
  }
}

/**
 * Focus the first invalid field. An error under `sourceKind` alone belongs to no field (the
 * form sends a fixed source), so focus goes to the submit button, which that error describes.
 */
async function focusFirstInvalidField(): Promise<void> {
  await nextTick()
  if (importErrors.value.fromFile?.length) {
    fromFileInput.value?.focus()
  } else if (importErrors.value.setsFromFile?.length) {
    setsFromFileInput.value?.focus()
  } else if (importErrors.value.sourceKind?.length) {
    importSubmit.value?.focus()
  }
}

async function showImportErrors(errors: Partial<Record<AdminImportField, readonly string[]>>): Promise<void> {
  importErrors.value = errors
  void report('alert', importFailedCopy)
  await focusFirstInvalidField()
}

async function queueCatalog(kind: CatalogEnqueue): Promise<void> {
  if (busy.value) {
    return
  }
  const request: AdminCatalogImport = { source: kind === 'seed-refresh' ? 'seed' : 'snapshot' }
  if (kind === 'snapshot-import') {
    const cards = fromFile.value.trim()
    const sets = setsFromFile.value.trim()
    // The server ignores a blank path, which would quietly queue a plain snapshot refresh; the
    // local import needs its cards file.
    if (cards === '') {
      await showImportErrors({ fromFile: ["can't be blank"] })
      return
    }
    request.fromFile = cards
    if (sets !== '') {
      request.setsFromFile = sets
    }
    importErrors.value = {}
  }

  enqueueing.value = true
  try {
    const outcome = await enqueueCatalogImport(request)
    if (messages.isUnmounted()) {
      return
    }
    if (outcome.ok) {
      if (kind === 'snapshot-import') {
        fromFile.value = ''
        setsFromFile.value = ''
      }
      void report('status', enqueueSuccessCopy(kind, outcome.data))
    } else if (denyIfForbidden(outcome.problem) || handledElsewhere(outcome.problem)) {
      return
    } else if (outcome.problem.kind === 'validation') {
      const errors = validationErrors(outcome.problem)
      if (kind === 'snapshot-import') {
        await showImportErrors(errors)
      } else {
        const detail = Object.values(errors).flat().join(' ')
        void report('alert', detail === '' ? enqueueFailureCopy(kind) : `${enqueueFailureCopy(kind)} ${detail}`)
      }
    } else if (outcome.problem.kind === 'payload-too-large' && kind === 'snapshot-import') {
      await showImportErrors({ fromFile: [pathsTooLongCopy] })
    } else {
      void report('alert', enqueueFailureCopy(kind))
    }
    await refetch()
  } finally {
    enqueueing.value = false
  }
}

// Focus: a control replaced by a re-read (a Cancel Job button whose job is now cancelled) sends
// focus to the page heading rather than the page body.
const page = useTemplateRef<HTMLElement>('page')
const heading = useTemplateRef<HTMLElement>('heading')
useFocusRecovery(() => [data.value, failed.value], page, heading)
</script>

<template>
  <section
    ref="page"
    class="admin-page"
    aria-labelledby="admin-title"
  >
    <p class="eyebrow">
      Operations
    </p>
    <h1
      id="admin-title"
      ref="heading"
      class="admin-title"
      tabindex="-1"
    >
      Operator Console
    </h1>
    <p class="lede">
      Domain-grouped internal controls for catalog refresh, pricing, product access, and usage. Each
      section shows its last read; reload it, or take an action, to read it again.
    </p>

    <p
      class="admin-status"
      role="status"
    >
      {{ loading ? 'Loading the operator console…' : '' }}
    </p>
    <div
      class="notice"
      role="status"
      data-testid="admin-outcome"
    >
      {{ statusMessage }}
    </div>
    <div
      class="notice notice-error"
      role="alert"
      data-testid="admin-alert"
    >
      {{ alertMessage }}
    </div>

    <section
      v-if="failed"
      class="problem-panel"
      aria-labelledby="admin-problem-title"
    >
      <h2 id="admin-problem-title">
        Console Request Failed
      </h2>
      <p>The operator console could not be loaded. This is usually temporary.</p>
      <p
        v-if="loadProblem?.traceId"
        class="trace-id"
      >
        Trace ID: <code>{{ loadProblem.traceId }}</code>
      </p>
      <button
        type="button"
        class="button"
        :aria-busy="isFetching"
        @click="reload"
      >
        {{ isFetching ? 'Checking…' : 'Retry' }}
      </button>
    </section>

    <template v-else-if="consoleState">
      <div class="console-toolbar">
        <button
          type="button"
          class="button button-secondary"
          :aria-disabled="isFetching ? 'true' : undefined"
          @click="reload"
        >
          Reload Console
        </button>
      </div>

      <!-- Refresh health -->
      <section
        class="console-section"
        aria-labelledby="admin-refresh-health-title"
        data-testid="admin-section-refresh-health"
      >
        <p class="eyebrow">
          Refresh Health
        </p>
        <h2 id="admin-refresh-health-title">
          Cross-Domain Summaries
        </h2>
        <p class="section-lede">
          Latest successful refreshes, open failures, and live queue state for snapshot catalog
          work and pricing refresh work, grouped by domain.
        </p>
        <div
          v-if="refreshHealth?.degraded || !refreshHealth?.value"
          class="degraded-panel"
          data-testid="admin-degraded"
        >
          <p>
            Cross-domain refresh health could not be loaded. Retry the page or inspect the server
            logs before trusting refresh status.
          </p>
        </div>
        <div
          v-else
          class="domain-grid"
        >
          <article
            v-for="summary in refreshHealth.value.domains"
            :key="summary.domain"
            class="domain-card"
            :aria-labelledby="`admin-domain-${summary.domain}`"
          >
            <p class="eyebrow">
              {{ summary.domainLabel }}
            </p>
            <h3 :id="`admin-domain-${summary.domain}`">
              {{ summary.refreshLabel }}
            </h3>
            <AdminStateBadge
              :tone="freshnessTone(summary.freshnessStatus)"
              :label="freshnessLabel(summary.freshnessStatus)"
            />
            <dl class="fact-list">
              <div>
                <dt>Latest success</dt>
                <dd>{{ refreshHealthSuccessCopy(summary) }}</dd>
              </div>
              <div>
                <dt>Open failures</dt>
                <dd>{{ openFailureCopy(summary.openFailureCount) }}</dd>
              </div>
              <div>
                <dt>Queue state</dt>
                <dd>{{ queueCopy(summary.queueState) }}</dd>
              </div>
            </dl>
            <ul
              v-if="summary.openFailures.length > 0"
              class="failure-list"
              :aria-label="`${summary.domainLabel} open failures`"
            >
              <li
                v-for="failure in summary.openFailures"
                :key="failure.id"
              >
                <AdminStateBadge
                  :state="failure.state"
                  :label="failure.stateLabel"
                />
                <RouterLink :to="{ name: 'admin-job', params: { id: String(failure.id) } }">
                  {{ failure.operationLabel }} job #{{ failure.id }}
                </RouterLink>
                <p>{{ failureDetailCopy(failure) }}</p>
              </li>
              <li
                v-if="summary.openFailureCount > summary.openFailures.length"
                class="more-failures"
              >
                {{ moreFailuresCopy(summary.openFailureCount - summary.openFailures.length) }}
              </li>
            </ul>
          </article>
        </div>
      </section>

      <!-- Pricing -->
      <section
        class="console-section"
        aria-labelledby="admin-pricing-title"
        data-testid="admin-section-pricing"
      >
        <p class="eyebrow">
          Pricing
        </p>
        <h2 id="admin-pricing-title">
          Price Freshness
        </h2>
        <div class="control">
          <button
            type="button"
            class="button"
            aria-describedby="admin-pricing-enqueue-copy"
            :aria-disabled="busy || !pricingReady ? 'true' : undefined"
            @click="queuePricing"
          >
            Queue Pricing Refresh
          </button>
          <p
            id="admin-pricing-enqueue-copy"
            class="control-copy"
          >
            {{ pricingCopy }}
          </p>
        </div>
        <div
          v-if="pricing?.degraded || !pricing?.value"
          class="degraded-panel"
          data-testid="admin-degraded"
        >
          <p>
            Pricing freshness status could not be loaded. Retry the page or inspect the server logs
            before trusting the queue state.
          </p>
        </div>
        <template v-else>
          <div class="freshness">
            <div class="freshness-badges">
              <AdminStateBadge
                :tone="freshnessTone(pricing.value.freshness.status)"
                :label="freshnessLabel(pricing.value.freshness.status)"
              />
              <span class="cadence">Daily cadence: <code>{{ pricing.value.scheduleCron }}</code></span>
            </div>
            <p>{{ pricingStatusCopy(pricing.value.freshness, pricing.value.latestAttempt) }}</p>
            <p
              v-if="pricing.value.freshness.lastRefreshedAt"
              class="freshness-note"
            >
              Last successful or skipped refresh: {{ formatInstant(pricing.value.freshness.lastRefreshedAt) }}
            </p>
          </div>
          <h3>Recent Pricing Jobs</h3>
          <p
            v-if="pricing.value.recentJobs.length === 0"
            class="empty-copy"
          >
            No persisted pricing refresh jobs have been recorded yet.
          </p>
          <AdminJobList
            v-else
            label="Recent pricing jobs"
            :jobs="pricing.value.recentJobs"
            variant="pricing"
            :busy="busy"
            @action="jobs.run"
          />
        </template>
      </section>

      <!-- Card data -->
      <section
        class="console-section"
        aria-labelledby="admin-card-data-title"
        data-testid="admin-section-card-data"
      >
        <p class="eyebrow">
          Card Data
        </p>
        <h2 id="admin-card-data-title">
          Catalog Refresh Jobs
        </h2>
        <p class="section-lede">
          Queue catalog work from the browser. Snapshot refresh, local-file snapshot import, and
          committed-seed refresh share one job history.
        </p>
        <div
          v-if="cardData?.degraded || !cardData?.value"
          class="degraded-panel"
          data-testid="admin-degraded"
        >
          <p>
            Catalog refresh status could not be loaded. Retry the page or inspect the server logs
            before trusting the broader-catalog controls.
          </p>
        </div>
        <template v-else>
          <div class="freshness">
            <div class="freshness-badges">
              <AdminStateBadge
                :tone="freshnessTone(cardData.value.snapshotFreshness.status)"
                :label="freshnessLabel(cardData.value.snapshotFreshness.status)"
              />
              <span class="cadence">Weekly cadence: <code>{{ cardData.value.snapshotScheduleCron }}</code></span>
            </div>
            <p>{{ snapshotStatusCopy(cardData.value.snapshotFreshness, cardData.value.latestSnapshotAttempt) }}</p>
            <p
              v-if="cardData.value.snapshotFreshness.lastRefreshedAt"
              class="freshness-note"
            >
              Last successful snapshot refresh: {{ formatInstant(cardData.value.snapshotFreshness.lastRefreshedAt) }}
            </p>
          </div>

          <div class="control-grid">
            <section
              class="control-card"
              aria-labelledby="admin-snapshot-title"
            >
              <h3 id="admin-snapshot-title">
                Queue Snapshot Refresh
              </h3>
              <p>
                Uses the cached upstream snapshot path. If the dataset is unchanged, the job records
                a skipped import instead of pretending new card data arrived.
              </p>
              <button
                type="button"
                class="button"
                :aria-disabled="busy ? 'true' : undefined"
                @click="queueCatalog('snapshot-refresh')"
              >
                Queue Snapshot Refresh
              </button>
            </section>

            <section
              class="control-card"
              aria-labelledby="admin-import-title"
            >
              <h3 id="admin-import-title">
                Queue Local Snapshot Import
              </h3>
              <p>
                Server-local file paths, checked by the server, for the same snapshot job. Leave the
                sets path blank to reuse the committed sets seed.
              </p>
              <form
                novalidate
                @submit.prevent="queueCatalog('snapshot-import')"
              >
                <div class="field">
                  <label for="admin-import-from-file">Cards snapshot file</label>
                  <input
                    id="admin-import-from-file"
                    ref="fromFileInput"
                    v-model="fromFile"
                    type="text"
                    autocomplete="off"
                    spellcheck="false"
                    placeholder="/imports/default-cards.json.gz"
                    :aria-invalid="fieldErrors('fromFile') ? 'true' : undefined"
                    :aria-describedby="fieldErrors('fromFile') ? 'admin-import-from-file-error' : undefined"
                  >
                  <p
                    v-if="fieldErrors('fromFile')"
                    id="admin-import-from-file-error"
                    class="field-error"
                  >
                    {{ fieldErrors('fromFile') }}
                  </p>
                </div>
                <div class="field">
                  <label for="admin-import-sets-from-file">Sets file (optional)</label>
                  <input
                    id="admin-import-sets-from-file"
                    ref="setsFromFileInput"
                    v-model="setsFromFile"
                    type="text"
                    autocomplete="off"
                    spellcheck="false"
                    placeholder="/imports/sets.json"
                    :aria-invalid="fieldErrors('setsFromFile') ? 'true' : undefined"
                    :aria-describedby="fieldErrors('setsFromFile') ? 'admin-import-sets-from-file-error' : undefined"
                  >
                  <p
                    v-if="fieldErrors('setsFromFile')"
                    id="admin-import-sets-from-file-error"
                    class="field-error"
                  >
                    {{ fieldErrors('setsFromFile') }}
                  </p>
                </div>
                <p
                  v-if="fieldErrors('sourceKind')"
                  id="admin-import-source-error"
                  class="field-error"
                >
                  {{ fieldErrors('sourceKind') }}
                </p>
                <p
                  v-if="hasImportErrors"
                  class="field-error"
                >
                  Local snapshot import could not be queued. Fix the highlighted file-path errors and
                  try again.
                </p>
                <div class="form-actions">
                  <button
                    ref="importSubmit"
                    type="submit"
                    class="button"
                    :aria-disabled="busy ? 'true' : undefined"
                    :aria-describedby="fieldErrors('sourceKind') ? 'admin-import-source-error' : undefined"
                  >
                    Queue Local Snapshot Import
                  </button>
                </div>
              </form>
            </section>

            <section
              class="control-card"
              aria-labelledby="admin-seed-title"
            >
              <h3 id="admin-seed-title">
                Queue Seed Refresh
              </h3>
              <p>
                Reimports the committed development seed into the local catalog. A duplicate
                incomplete seed job reuses the existing job instead of stacking more work.
              </p>
              <button
                type="button"
                class="button"
                :aria-disabled="busy ? 'true' : undefined"
                @click="queueCatalog('seed-refresh')"
              >
                Queue Seed Refresh
              </button>
            </section>
          </div>

          <section
            class="signals"
            aria-labelledby="admin-signals-title"
            data-testid="admin-signals"
          >
            <p class="eyebrow">
              Smart Signals
            </p>
            <h3 id="admin-signals-title">
              Recent Bounded Evidence
            </h3>
            <p>
              Persisted daily smart-signal evaluations only. The console never evaluates Scryfall
              signals itself, and the weekly snapshot and daily pricing cadences remain the safety
              net.
            </p>
            <div
              v-if="!signalEvidence || signalEvidence.degraded"
              class="degraded-panel degraded-warning"
              data-testid="admin-degraded"
            >
              <p>
                Smart-signal evidence could not be loaded. Do not trust this subsection until the
                seam recovers. Snapshot controls and refresh-job history remain usable.
              </p>
            </div>
            <template v-else>
              <p class="cadence">
                Daily cadence: <code>{{ cardData.value.signalScheduleCron }}</code>
              </p>
              <p
                v-if="signalEvidence.recentEvaluations.length === 0"
                class="empty-copy"
              >
                No smart-signal evaluations have been recorded yet. The daily worker and weekly
                snapshot cadence remain the current safety net.
              </p>
              <ul
                v-else
                class="signal-list"
                aria-label="Recent smart-signal evaluations"
              >
                <li
                  v-for="evaluation in signalEvidence.recentEvaluations"
                  :key="evaluation.id"
                >
                  <div class="freshness-badges">
                    <AdminStateBadge
                      :tone="decisionTone(evaluation.decision)"
                      :label="decisionLabel(evaluation.decision)"
                    />
                    <span class="signal-keys">{{ signalKeysCopy(evaluation) }}</span>
                  </div>
                  <p>{{ evaluation.reasonSummary }}</p>
                  <p class="freshness-note">
                    Evaluated {{ formatInstant(evaluation.evaluatedAt) }}
                  </p>
                  <dl class="fact-list">
                    <div>
                      <dt>Observed default_cards</dt>
                      <dd>{{ observedBulkCopy(evaluation) }}</dd>
                    </div>
                    <div>
                      <dt>Observed released sets</dt>
                      <dd>{{ observedSetsCopy(evaluation) }}</dd>
                    </div>
                  </dl>
                  <p>
                    {{ linkedJobCopy(evaluation) }}
                    <RouterLink
                      v-if="linkedJobId(evaluation) !== null"
                      :to="{ name: 'admin-job', params: { id: String(linkedJobId(evaluation)) } }"
                    >
                      Inspect linked job <span class="visually-hidden">#{{ linkedJobId(evaluation) }}</span>
                    </RouterLink>
                  </p>
                </li>
              </ul>
            </template>
          </section>

          <h3>Recent Card Data Jobs</h3>
          <p
            v-if="cardData.value.recentJobs.length === 0"
            class="empty-copy"
          >
            No persisted catalog refresh jobs have been recorded yet.
          </p>
          <AdminJobList
            v-else
            label="Recent card data jobs"
            :jobs="cardData.value.recentJobs"
            variant="card-data"
            :busy="busy"
            @action="jobs.run"
          />
        </template>
      </section>
    </template>

    <!-- Product access and usage: each loads through its own request, apart from the console read. -->
    <template v-if="!denied">
      <AdminProductAccessSection :deny="denyIfForbidden" />
      <AdminUsageSection :deny="denyIfForbidden" />
    </template>

    <AdminConfirmDialog ref="dialog" />
  </section>
</template>

<style scoped>
.admin-page {
  width: 100%;
  min-width: 0;
  align-self: start;
}

.admin-title {
  max-width: none;
  font-size: var(--type-title);
}

.admin-status {
  margin: var(--space-lg) 0 0;
  color: var(--muted);
}

.admin-status:empty {
  margin: 0;
}

.console-toolbar {
  display: flex;
  justify-content: flex-end;
  margin-top: var(--space-xxl);
}

.console-section {
  margin-top: var(--space-section-lg);
  padding-top: var(--space-xxl);
  border-top: 1px solid var(--border);
}

.section-lede,
.console-section > p:not(.eyebrow),
.control-card p,
.signals > p {
  max-width: 62ch;
  color: var(--muted);
  line-height: var(--leading-body);
}

.degraded-panel {
  margin-top: var(--space-lg);
  padding: var(--space-md) var(--space-lg);
  border: 1px solid var(--border);
  border-left: var(--stripe-width) solid var(--danger);
  border-radius: var(--radius-sm);
  color: var(--text-strong);
}

.degraded-warning {
  border-left-color: var(--warning);
}

.degraded-panel p {
  margin: 0;
  color: var(--text-strong);
  line-height: var(--leading-body);
}

.domain-grid,
.control-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 20rem), 1fr));
  gap: var(--space-lg);
  margin-top: var(--space-lg);
}

.domain-card,
.control-card,
.freshness,
.signals {
  min-width: 0;
  padding: var(--space-lg);
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  background: var(--surface);
}

.freshness,
.signals {
  margin-top: var(--space-lg);
}

.domain-card h3,
.control-card h3,
.signals h3 {
  margin-top: 0;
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
  overflow-wrap: anywhere;
}

.failure-list,
.signal-list {
  display: grid;
  gap: var(--space-md);
  margin: var(--space-lg) 0 0;
  padding: 0;
  list-style: none;
}

.failure-list li,
.signal-list li {
  min-width: 0;
  padding: var(--space-md);
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  background: var(--surface-sunken);
  overflow-wrap: anywhere;
}

.failure-list p,
.signal-list p {
  margin: var(--space-sm) 0 0;
  color: var(--text-strong);
  line-height: var(--leading-snug);
}

.failure-list a {
  margin-left: var(--space-sm);
  font-weight: var(--weight-label);
}

.more-failures {
  color: var(--muted);
}

.freshness p {
  margin: var(--space-md) 0 0;
  color: var(--text-strong);
  line-height: var(--leading-body);
}

.freshness-badges {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-sm) var(--space-md);
}

.cadence,
.freshness-note,
.signal-keys {
  color: var(--muted);
  font-size: var(--type-sm);
}

.freshness .freshness-note,
.signals .freshness-note {
  color: var(--muted);
}

.control {
  display: grid;
  justify-items: start;
  gap: var(--space-sm);
  margin-top: var(--space-lg);
}

.control-copy {
  max-width: 50ch;
  margin: 0;
  color: var(--muted);
  line-height: var(--leading-snug);
}

.control-card form .field:first-child {
  margin-top: var(--space-lg);
}

.control-card input {
  width: 100%;
}

.control-card .field-error {
  margin-top: var(--space-sm);
  color: var(--danger-text);
}

.empty-copy {
  margin: var(--space-md) 0 0;
  color: var(--muted);
}

.problem-panel {
  margin-top: var(--space-xxl);
  padding: var(--pad-overlay);
  border: 1px solid var(--border);
  border-left: var(--stripe-width) solid var(--accent);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.problem-panel p {
  max-width: var(--measure);
  color: var(--muted);
  line-height: var(--leading-body);
}

.trace-id code {
  overflow-wrap: anywhere;
}
</style>
