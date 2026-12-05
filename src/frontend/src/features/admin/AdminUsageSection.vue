<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, ref, useTemplateRef, watch } from 'vue'

import type { AdminProblem } from '@/api'
import { useFocusRecovery } from '@/shared/focusRecovery'

import AdminStateBadge from './AdminStateBadge.vue'
import {
  activityDetail,
  activitySourceLabel,
  activityTitle,
  productEventsUsageCopy,
  snapshotsUsageCopy,
  usageCountCopy,
  usageDegradedCopy,
  usageLatestCopy,
  usageStatusLabel,
  usageStatusTone,
  usageUnavailableCopy,
  type UsageSource,
} from './analyticsPresentation'
import { handledElsewhere, useUnconfirmedSignOut } from './outcomes'
import { formatInstant } from './presentation'
import { adminUsageQuery } from './queries'

const props = defineProps<{
  /** The console's `403` handling: true when it took the problem. */
  deny: (problem: AdminProblem) => boolean
}>()

const { data, isError, isFetching, refetch } = useQuery(adminUsageQuery())

/** Set by a `403`: the console is leaving, so nothing from this read stays on screen. */
const denied = ref(false)
const usage = computed(() => (denied.value || data.value?.ok !== true ? null : data.value.data))
const loadProblem = computed<AdminProblem | null>(() => (data.value?.ok === false ? data.value.problem : null))
const loading = computed(() => !denied.value && data.value === undefined && !isError.value)
const unconfirmedSignOut = useUnconfirmedSignOut(loadProblem)
/** The analytics feature cannot be used, so the whole section is degraded. */
const unavailable = computed(() => !denied.value && loadProblem.value?.kind === 'analytics-unavailable')
const failed = computed(
  () =>
    !denied.value &&
    !unavailable.value &&
    (isError.value ||
      (loadProblem.value !== null && (!handledElsewhere(loadProblem.value) || unconfirmedSignOut.value))),
)

watch(loadProblem, (problem) => {
  if (problem !== null && props.deny(problem)) {
    denied.value = true
  }
})

const failedSources = computed<UsageSource[]>(() => {
  const current = usage.value
  if (current === null) {
    return []
  }
  return (['productEvents', 'analyticsSnapshots'] as const).filter((source) => current[source].status === 'error')
})

const activityEmptyCopy = computed(() =>
  failedSources.value.length === 0
    ? 'No product events or analytics snapshots have been recorded yet.'
    : 'No recent activity to show from the sources that loaded.',
)

const section = useTemplateRef<HTMLElement>('section')
const heading = useTemplateRef<HTMLElement>('heading')
// Retry Usage and Reload Usage live in different views; when the view swaps, focus moves to the
// section heading instead of dropping to the page body.
useFocusRecovery(() => [usage.value, failed.value, unavailable.value], section, heading)

/** A click while the section is already reading is ignored, rather than restarting the read. */
async function reload(): Promise<void> {
  if (isFetching.value) {
    return
  }
  await refetch()
}
</script>

<template>
  <section
    ref="section"
    class="usage-section"
    aria-labelledby="admin-usage-title"
    data-testid="admin-section-usage"
  >
    <p class="eyebrow">
      Usage
    </p>
    <h2
      id="admin-usage-title"
      ref="heading"
      tabindex="-1"
    >
      Operator Visibility
    </h2>
    <p class="section-lede">
      Reuses persisted product events and analytics snapshot rows so operators can see which
      collection-maintenance and premium-analytics surfaces are actually getting exercised.
    </p>
    <p
      class="usage-status"
      role="status"
    >
      {{ loading ? 'Loading usage…' : '' }}
    </p>

    <div
      v-if="failed || unavailable"
      class="degraded-panel"
      data-testid="admin-usage-failed"
    >
      <p v-if="unavailable">
        {{ usageUnavailableCopy }}
      </p>
      <p v-else>
        Usage could not be loaded. This is usually temporary.
      </p>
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
        {{ isFetching ? 'Checking…' : 'Retry Usage' }}
      </button>
    </div>

    <template v-else-if="usage">
      <div class="usage-toolbar">
        <button
          type="button"
          class="button button-secondary"
          :aria-disabled="isFetching ? 'true' : undefined"
          @click="reload"
        >
          Reload Usage
        </button>
      </div>

      <div
        v-if="failedSources.length > 0"
        class="degraded-panel degraded-warning"
        data-testid="admin-usage-degraded"
      >
        <p>{{ usageDegradedCopy(failedSources) }}</p>
      </div>

      <div class="usage-grid">
        <article
          class="usage-card"
          aria-labelledby="admin-usage-product-events-title"
          data-testid="admin-usage-card-product-events"
        >
          <div class="card-heading">
            <div>
              <p class="eyebrow">
                Product Events
              </p>
              <h3 id="admin-usage-product-events-title">
                Collection Interactions
              </h3>
            </div>
            <AdminStateBadge
              :tone="usageStatusTone(usage.productEvents.status)"
              :label="usageStatusLabel(usage.productEvents.status)"
            />
          </div>
          <dl class="fact-list">
            <div>
              <dt>Recent window</dt>
              <dd>{{ usageCountCopy(usage.productEvents.status, usage.productEvents.count) }}</dd>
            </div>
            <div>
              <dt>Users</dt>
              <dd>{{ usageCountCopy(usage.productEvents.status, usage.productEvents.distinctUsers) }}</dd>
            </div>
            <div>
              <dt>Latest activity</dt>
              <dd>{{ usageLatestCopy(usage.productEvents) }}</dd>
            </div>
          </dl>
          <p class="card-copy">
            {{ productEventsUsageCopy(usage.productEvents) }}
          </p>
        </article>

        <article
          class="usage-card"
          aria-labelledby="admin-usage-snapshots-title"
          data-testid="admin-usage-card-analytics-snapshots"
        >
          <div class="card-heading">
            <div>
              <p class="eyebrow">
                Analytics Snapshots
              </p>
              <h3 id="admin-usage-snapshots-title">
                Daily Value Rows
              </h3>
            </div>
            <AdminStateBadge
              :tone="usageStatusTone(usage.analyticsSnapshots.status)"
              :label="usageStatusLabel(usage.analyticsSnapshots.status)"
            />
          </div>
          <dl class="fact-list">
            <div>
              <dt>Recent window</dt>
              <dd>{{ usageCountCopy(usage.analyticsSnapshots.status, usage.analyticsSnapshots.count) }}</dd>
            </div>
            <div>
              <dt>Users</dt>
              <dd>{{ usageCountCopy(usage.analyticsSnapshots.status, usage.analyticsSnapshots.distinctUsers) }}</dd>
            </div>
            <div>
              <dt>Latest activity</dt>
              <dd>{{ usageLatestCopy(usage.analyticsSnapshots) }}</dd>
            </div>
            <div>
              <dt>Waiting retries</dt>
              <dd>
                {{ usageCountCopy(usage.analyticsSnapshots.status, usage.analyticsSnapshots.captureRetries.waiting) }}
              </dd>
            </div>
            <div>
              <dt>Abandoned retries</dt>
              <dd>
                {{ usageCountCopy(usage.analyticsSnapshots.status, usage.analyticsSnapshots.captureRetries.abandoned) }}
              </dd>
            </div>
          </dl>
          <p class="card-copy">
            {{ snapshotsUsageCopy(usage.analyticsSnapshots) }}
          </p>
        </article>
      </div>

      <section
        class="usage-card activity"
        aria-labelledby="admin-usage-activity-title"
      >
        <p class="eyebrow">
          Recent Activity
        </p>
        <h3 id="admin-usage-activity-title">
          Bounded Activity Feed
        </h3>
        <p class="card-copy">
          Shows the newest persisted product events and analytics snapshot refreshes without
          inventing a second admin-only event stream.
        </p>
        <p
          v-if="usage.recentActivity.length === 0"
          class="empty-copy"
          data-testid="admin-usage-activity-empty"
        >
          {{ activityEmptyCopy }}
        </p>
        <ul
          v-else
          class="activity-list"
          aria-label="Recent usage activity"
        >
          <li
            v-for="(activity, index) in usage.recentActivity"
            :key="`${activity.source}-${activity.occurredAt}-${index}`"
          >
            <div class="activity-heading">
              <AdminStateBadge
                :tone="activity.source === 'product_event' ? 'info' : 'neutral'"
                :label="activitySourceLabel(activity)"
              />
              <span class="activity-title">{{ activityTitle(activity) }}</span>
            </div>
            <p>{{ activityDetail(activity) }}</p>
            <p class="activity-time">
              {{ formatInstant(activity.occurredAt) }}
            </p>
          </li>
        </ul>
      </section>
    </template>
  </section>
</template>

<style scoped>
.usage-section {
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

.usage-status {
  margin: var(--space-lg) 0 0;
  color: var(--muted);
}

.usage-status:empty {
  margin: 0;
}

.usage-toolbar {
  display: flex;
  justify-content: flex-end;
  margin-top: var(--space-lg);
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
  margin: 0 0 var(--space-md);
  color: var(--text-strong);
  line-height: var(--leading-body);
}

.degraded-panel p:last-child {
  margin-bottom: 0;
}

.trace-id code {
  overflow-wrap: anywhere;
}

.usage-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 20rem), 1fr));
  gap: var(--space-lg);
  margin-top: var(--space-lg);
}

.usage-card {
  min-width: 0;
  padding: var(--space-lg);
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  background: var(--surface);
}

.activity {
  margin-top: var(--space-lg);
}

.usage-card h3 {
  margin-top: 0;
}

.card-heading {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-start;
  justify-content: space-between;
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
  margin: var(--space-md) 0 0;
  color: var(--muted);
}

.activity-list {
  display: grid;
  gap: var(--space-md);
  margin: var(--space-lg) 0 0;
  padding: 0;
  list-style: none;
}

.activity-list li {
  min-width: 0;
  padding: var(--space-md);
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  background: var(--surface-sunken);
  overflow-wrap: anywhere;
}

.activity-heading {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-sm);
}

.activity-title {
  color: var(--text-strong);
  font-weight: var(--weight-label);
}

.activity-list p {
  margin: var(--space-sm) 0 0;
  color: var(--text-strong);
  line-height: var(--leading-snug);
}

.activity-list .activity-time {
  color: var(--muted);
  font-size: var(--type-sm);
}
</style>
