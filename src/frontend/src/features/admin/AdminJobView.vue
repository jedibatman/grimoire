<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, ref, useTemplateRef, watch } from 'vue'
import { RouterLink, useRoute } from 'vue-router'

import type { AdminProblem } from '@/api'
import { useFocusRecovery } from '@/shared/focusRecovery'

import AdminConfirmDialog from './AdminConfirmDialog.vue'
import { handledElsewhere, useJobActions, useOutcomeMessages, useUnconfirmedSignOut } from './outcomes'
import {
  canCancel,
  canRetry,
  countCopy,
  failureDetails,
  formatInstant,
  importStatusCopy,
  isJobId,
  isPricingJob,
  jobModeLabel,
  presentText,
  pricingRefreshStatusCopy,
  type JobAction,
} from './presentation'
import { adminJobQuery, useAdministratorDenial } from './queries'

const route = useRoute()
const jobId = computed(() => String(route.params['id'] ?? ''))
/** A malformed identifier is not found, in place, with no request. */
const validId = computed(() => isJobId(jobId.value))

const { data, isError, isFetching, refetch } = useQuery(() => ({ ...adminJobQuery(jobId.value), enabled: validId.value }))
const deny = useAdministratorDenial()
const messages = useOutcomeMessages()
const { status: statusMessage, alert: alertMessage, report } = messages

const denied = ref(false)
function denyIfForbidden(problem: AdminProblem): boolean {
  if (deny(problem)) {
    denied.value = true
    return true
  }
  return false
}

const job = computed(() => (denied.value || !validId.value || data.value?.ok !== true ? null : data.value.data))
const loadProblem = computed<AdminProblem | null>(() => (data.value?.ok === false ? data.value.problem : null))
watch(loadProblem, (problem) => {
  if (problem !== null) {
    denyIfForbidden(problem)
  }
})

const notFound = computed(() => !denied.value && (!validId.value || loadProblem.value?.kind === 'job-not-found'))
const loading = computed(() => !denied.value && validId.value && data.value === undefined && !isError.value)
/** A `401` the session recheck did not confirm as a sign-out: shown as a failure, not left blank. */
const unconfirmedSignOut = useUnconfirmedSignOut(loadProblem)
const failed = computed(
  () =>
    !denied.value &&
    !notFound.value &&
    (isError.value ||
      (loadProblem.value !== null &&
        loadProblem.value.kind !== 'forbidden' &&
        (!handledElsewhere(loadProblem.value) || unconfirmedSignOut.value))),
)

const title = computed(() => (job.value ? `${job.value.operationLabel} Job #${String(job.value.id)}` : 'Refresh Job'))
const pricing = computed(() => (job.value ? isPricingJob(job.value) : false))
const failures = computed(() => (job.value ? failureDetails(job.value) : []))
const warning = computed(() => presentText(job.value?.importWarningSummary))

const dialog = useTemplateRef<InstanceType<typeof AdminConfirmDialog>>('dialog')
const actions = useJobActions({ dialog, report, deny: denyIfForbidden, reread: () => refetch(), isUnmounted: messages.isUnmounted })
const actionBusy = actions.busy

function act(action: JobAction, event: MouseEvent): void {
  if (job.value) {
    void actions.run(action, job.value, event.currentTarget instanceof HTMLElement ? event.currentTarget : null)
  }
}

const lifecycle = computed<{ label: string; at: string | null }[]>(() =>
  job.value
    ? [
        { label: 'Inserted', at: job.value.insertedAt },
        { label: 'Scheduled', at: job.value.scheduledAt },
        { label: 'Attempted', at: job.value.attemptedAt },
        { label: 'Completed', at: job.value.completedAt },
        { label: 'Cancelled', at: job.value.cancelledAt },
        { label: 'Discarded', at: job.value.discardedAt },
      ]
    : [],
)

const page = useTemplateRef<HTMLElement>('page')
const heading = useTemplateRef<HTMLElement>('heading')
useFocusRecovery(() => [data.value, failed.value], page, heading)
</script>

<template>
  <section
    ref="page"
    class="admin-page"
    aria-labelledby="admin-job-title"
  >
    <p class="eyebrow">
      Operations
    </p>
    <h1
      id="admin-job-title"
      ref="heading"
      class="admin-title"
      tabindex="-1"
    >
      {{ title }}
    </h1>
    <p class="lede">
      Queue, state, attempts, timestamps, linked audit truth, and safe controls for one persisted
      refresh job.
    </p>
    <RouterLink
      class="text-link"
      :to="{ name: 'admin' }"
    >
      Back To Operator Console
    </RouterLink>

    <p
      class="admin-status"
      role="status"
    >
      {{ loading ? 'Loading the refresh job…' : '' }}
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
      v-if="notFound"
      class="problem-panel"
      aria-labelledby="admin-job-problem-title"
    >
      <h2 id="admin-job-problem-title">
        Job Not Found
      </h2>
      <p>
        No catalog or pricing refresh job has this identifier. It may have been pruned, or the link
        may be wrong or out of date.
      </p>
      <RouterLink
        class="button"
        :to="{ name: 'admin' }"
      >
        Return To Operator Console
      </RouterLink>
    </section>

    <section
      v-else-if="failed"
      class="problem-panel"
      aria-labelledby="admin-job-problem-title"
    >
      <h2 id="admin-job-problem-title">
        Job Request Failed
      </h2>
      <p>The refresh job could not be loaded. This is usually temporary.</p>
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
        @click="refetch()"
      >
        {{ isFetching ? 'Checking…' : 'Retry' }}
      </button>
    </section>

    <template v-else-if="job">
      <dl class="summary-grid">
        <div>
          <dt>State</dt>
          <dd>{{ job.stateLabel }}</dd>
          <dd class="summary-note">
            Queue: {{ job.queue }}
          </dd>
        </div>
        <div>
          <dt>Attempts</dt>
          <dd>{{ job.attempt }}/{{ job.maxAttempts }}</dd>
          <dd class="summary-note">
            Retries stay in the job record instead of hiding failures.
          </dd>
        </div>
        <div>
          <dt>Mode</dt>
          <dd>{{ jobModeLabel(job) }}</dd>
          <dd class="summary-note">
            Domain: {{ job.domainLabel }}
          </dd>
        </div>
        <div>
          <dt>{{ pricing ? 'Refresh outcome' : 'Import outcome' }}</dt>
          <dd>{{ pricing ? pricingRefreshStatusCopy(job.pricingRefreshStatus) : importStatusCopy(job.importStatus) }}</dd>
          <dd class="summary-note">
            {{
              pricing
                ? 'Linked pricing refresh rows stay the source of truth for pricing audit details.'
                : 'Linked import rows stay the source of truth for catalog audit details.'
            }}
          </dd>
        </div>
      </dl>

      <section
        class="detail-section"
        aria-labelledby="admin-job-controls-title"
      >
        <p class="eyebrow">
          Safe Controls
        </p>
        <h2 id="admin-job-controls-title">
          Retry Or Cancel With Guardrails
        </h2>
        <p class="section-lede">
          Controls fail closed if the job's state changed since the page loaded. Buttons appear only
          when the current state is eligible.
        </p>
        <div
          v-if="canRetry(job) || canCancel(job)"
          class="form-actions"
        >
          <button
            v-if="canRetry(job)"
            type="button"
            class="button"
            :aria-disabled="actionBusy ? 'true' : undefined"
            @click="act('retry', $event)"
          >
            Retry Job
          </button>
          <button
            v-if="canCancel(job)"
            type="button"
            class="button"
            :aria-disabled="actionBusy ? 'true' : undefined"
            @click="act('cancel', $event)"
          >
            Cancel Job
          </button>
        </div>
        <p
          v-else
          class="section-lede"
        >
          No safe operator actions are available while this job is {{ job.stateLabel.toLowerCase() }}.
        </p>
      </section>

      <div class="detail-grid">
        <section
          class="detail-card"
          aria-labelledby="admin-job-lifecycle-title"
        >
          <h2 id="admin-job-lifecycle-title">
            Job Lifecycle
          </h2>
          <dl class="pair-list">
            <div
              v-for="entry in lifecycle"
              :key="entry.label"
            >
              <dt>{{ entry.label }}</dt>
              <dd>{{ formatInstant(entry.at) }}</dd>
            </div>
          </dl>
        </section>

        <section
          v-if="pricing"
          class="detail-card"
          aria-labelledby="admin-job-audit-title"
        >
          <h2 id="admin-job-audit-title">
            Linked Pricing Refresh
          </h2>
          <template v-if="job.pricingRefreshId">
            <dl class="pair-list">
              <div>
                <dt>Refresh id</dt>
                <dd><code>{{ job.pricingRefreshId }}</code></dd>
              </div>
              <div>
                <dt>Status</dt>
                <dd>{{ pricingRefreshStatusCopy(job.pricingRefreshStatus) }}</dd>
              </div>
              <div>
                <dt>Started</dt>
                <dd>{{ formatInstant(job.pricingRefreshStartedAt) }}</dd>
              </div>
              <div>
                <dt>Finished</dt>
                <dd>{{ formatInstant(job.pricingRefreshFinishedAt) }}</dd>
              </div>
            </dl>
            <dl class="count-grid">
              <div>
                <dt>Matched prints</dt>
                <dd>{{ countCopy(job.pricingRefreshMatchedPrintCount) }}</dd>
              </div>
              <div>
                <dt>Updated prints</dt>
                <dd>{{ countCopy(job.pricingRefreshUpdatedPrintCount) }}</dd>
              </div>
              <div>
                <dt>Missing prints</dt>
                <dd>{{ countCopy(job.pricingRefreshMissingPrintCount) }}</dd>
              </div>
            </dl>
          </template>
          <p
            v-else
            class="section-lede"
          >
            No linked pricing refresh row exists yet. That is expected for queued work that has not
            started yet.
          </p>
        </section>

        <section
          v-else
          class="detail-card"
          aria-labelledby="admin-job-audit-title"
        >
          <h2 id="admin-job-audit-title">
            Linked Catalog Import
          </h2>
          <template v-if="job.importId">
            <dl class="pair-list">
              <div>
                <dt>Import id</dt>
                <dd><code>{{ job.importId }}</code></dd>
              </div>
              <div>
                <dt>Status</dt>
                <dd>{{ importStatusCopy(job.importStatus) }}</dd>
              </div>
              <div>
                <dt>Started</dt>
                <dd>{{ formatInstant(job.importStartedAt) }}</dd>
              </div>
              <div>
                <dt>Finished</dt>
                <dd>{{ formatInstant(job.importFinishedAt) }}</dd>
              </div>
              <div>
                <dt>Cards source updated</dt>
                <dd>{{ formatInstant(job.importSourceUpdatedAt) }}</dd>
              </div>
              <div>
                <dt>Sets source updated</dt>
                <dd>{{ formatInstant(job.importSetsUpdatedAt) }}</dd>
              </div>
            </dl>
            <dl class="count-grid">
              <div>
                <dt>Cards source rows</dt>
                <dd>{{ countCopy(job.importCardCount) }}</dd>
              </div>
              <div>
                <dt>Oracle cards</dt>
                <dd>{{ countCopy(job.importOracleCount) }}</dd>
              </div>
              <div>
                <dt>Prints</dt>
                <dd>{{ countCopy(job.importPrintCount) }}</dd>
              </div>
              <div>
                <dt>Sets</dt>
                <dd>{{ countCopy(job.importSetCount) }}</dd>
              </div>
              <div>
                <dt>Skipped rows</dt>
                <dd>{{ countCopy(job.importSkippedCount) }}</dd>
              </div>
            </dl>
          </template>
          <p
            v-else
            class="section-lede"
          >
            No linked catalog import row exists yet. That is expected for queued work that has not
            started, or for seed runs that completed without a new import record.
          </p>
        </section>
      </div>

      <section
        v-if="failures.length > 0"
        class="detail-section"
        aria-labelledby="admin-job-failures-title"
      >
        <h2 id="admin-job-failures-title">
          Failure Details
        </h2>
        <article
          v-for="failure in failures"
          :key="failure.title"
          class="failure-card"
        >
          <h3>{{ failure.title }}</h3>
          <p>{{ failure.detail }}</p>
        </article>
      </section>

      <section
        v-if="warning"
        class="detail-section"
        aria-labelledby="admin-job-warning-title"
      >
        <h2 id="admin-job-warning-title">
          Import Warning Summary
        </h2>
        <p class="warning-text">
          {{ warning }}
        </p>
      </section>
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

.summary-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 13rem), 1fr));
  gap: var(--space-lg);
  margin: var(--space-section) 0 0;
}

.summary-grid div,
.detail-card {
  min-width: 0;
  padding: var(--space-lg);
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  background: var(--surface);
}

.summary-grid dt,
.pair-list dt,
.count-grid dt {
  color: var(--muted);
  font-size: var(--type-xs);
  letter-spacing: var(--tracking-caps);
  text-transform: uppercase;
}

.summary-grid dd {
  margin: var(--space-xs) 0 0;
  color: var(--text-strong);
  font-size: var(--type-xl);
  font-weight: var(--weight-label);
  overflow-wrap: anywhere;
}

.summary-grid .summary-note {
  color: var(--muted);
  font-size: var(--type-sm);
  font-weight: var(--weight-regular);
  line-height: var(--leading-snug);
}

.detail-section {
  margin-top: var(--space-section-lg);
  padding-top: var(--space-xxl);
  border-top: 1px solid var(--border);
}

.section-lede {
  max-width: 62ch;
  color: var(--muted);
  line-height: var(--leading-body);
}

.detail-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 22rem), 1fr));
  gap: var(--space-lg);
  margin-top: var(--space-section-lg);
}

.pair-list {
  display: grid;
  gap: var(--space-sm);
  margin: var(--space-lg) 0 0;
}

.pair-list div {
  display: flex;
  flex-wrap: wrap;
  justify-content: space-between;
  gap: var(--space-xxs) var(--space-lg);
  padding-bottom: var(--space-sm);
  border-bottom: 1px solid var(--border);
}

.pair-list dd {
  margin: 0;
  color: var(--text-strong);
  overflow-wrap: anywhere;
}

.count-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(8rem, 1fr));
  gap: var(--space-md);
  margin: var(--space-lg) 0 0;
}

.count-grid div {
  padding: var(--space-md);
  border-radius: var(--radius-sm);
  background: var(--surface-sunken);
}

.count-grid dd {
  margin: var(--space-xxs) 0 0;
  color: var(--text-strong);
  font-size: var(--type-lg);
  font-weight: var(--weight-label);
}

.failure-card {
  margin-top: var(--space-lg);
  padding: var(--space-lg);
  border: 1px solid var(--border);
  border-left: var(--stripe-width) solid var(--danger);
  border-radius: var(--radius-sm);
}

.failure-card h3 {
  margin: 0;
}

.failure-card p,
.warning-text {
  margin: var(--space-md) 0 0;
  color: var(--text-strong);
  line-height: var(--leading-body);
  white-space: pre-wrap;
  overflow-wrap: anywhere;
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
