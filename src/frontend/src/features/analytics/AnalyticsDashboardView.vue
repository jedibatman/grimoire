<script setup lang="ts">
import { useQuery, useQueryClient } from '@tanstack/vue-query'
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { RouterLink, useRouter } from 'vue-router'

import type { AnalyticsProblem } from '@/api'
import { announce } from '@/shared/announcer'
import { refreshSession, reportAnalyticsDenied } from '@/shared/session'

import AnalyticsMovementTable from './AnalyticsMovementTable.vue'
import {
  analyticsLoadFailureMessage,
  concentrationEmptyMessage,
  historyEmptyMessage,
  latestSnapshotCopy,
  loadedMessage,
  loadingMessage,
  missingPricing,
  movementEmptyMessage,
  positionDetail,
  pricesChangedCopy,
  pricingCaption,
  snapshotStatusCopy,
  snapshotStatusLabel,
} from './presentation'
import { analyticsDashboardQuery, analyticsQueryKeys, useAnalyticsOwner } from './queries'

const owner = useAnalyticsOwner()
const queryClient = useQueryClient()
const router = useRouter()
const query = useQuery(() => analyticsDashboardQuery(owner.value))

/** Set once the page is leaving after a failure: nothing from the dashboard stays on screen. */
const leaving = ref(false)
let unmounted = false
onBeforeUnmount(() => {
  unmounted = true
})

const outcome = computed(() => query.data.value)
const dashboard = computed(() => (!leaving.value && outcome.value?.ok === true ? outcome.value.data : null))
const loading = computed(
  () => owner.value !== '' && !leaving.value && outcome.value === undefined && !query.isError.value,
)
const statusText = computed(() => {
  if (loading.value) {
    return loadingMessage
  }
  return dashboard.value === null ? '' : loadedMessage(dashboard.value.snapshotStatus)
})

/** History newest first; the response lists it in chronological order. */
const historyRows = computed(() => (dashboard.value === null ? [] : [...dashboard.value.history].reverse()))

/** A `503` or an unexpected failure: back to the collection, with the failure announced there. */
async function leaveWithLoadFailure(): Promise<void> {
  if (unmounted || leaving.value) {
    return
  }
  leaving.value = true
  queryClient.removeQueries({ queryKey: analyticsQueryKeys.all })
  await router.replace({ name: 'collection' })
  void announce(analyticsLoadFailureMessage)
}

async function handleProblem(problem: AnalyticsProblem): Promise<void> {
  if (problem.kind === 'forbidden') {
    // The server no longer grants the capability: session handling rechecks the status (so the
    // header link goes) and leaves for the collection with the denial announced.
    leaving.value = true
    queryClient.removeQueries({ queryKey: analyticsQueryKeys.all })
    void reportAnalyticsDenied()
    return
  }
  if (problem.kind === 'principal-changed') {
    // Session handling rechecks and shows the page for the account now signed in.
    return
  }
  if (problem.kind === 'unauthenticated') {
    // The transport already asked for a recheck; a signed-out answer goes to sign-in. Only a
    // session that still reads as signed in (or cannot be read) is a load failure here.
    const session = await refreshSession()
    if (session.ok && !session.data.authenticated) {
      return
    }
  }
  await leaveWithLoadFailure()
}

watch(
  outcome,
  (current) => {
    if (current !== undefined && !current.ok) {
      void handleProblem(current.problem)
    }
  },
  { immediate: true },
)

watch(
  () => query.isError.value,
  (failed) => {
    if (failed) {
      void leaveWithLoadFailure()
    }
  },
  { immediate: true },
)
</script>

<template>
  <section
    class="analytics-page"
    aria-labelledby="analytics-title"
  >
    <header class="analytics-header">
      <div>
        <p class="eyebrow">
          Collection Insights
        </p>
        <h1
          id="analytics-title"
          tabindex="-1"
        >
          Premium Analytics
        </h1>
        <p class="lede">
          Snapshot-backed collection history, movers, losers, and concentration for entitled accounts.
        </p>
      </div>
      <RouterLink
        class="button button-secondary"
        :to="{ name: 'collection' }"
      >
        Back to collection
      </RouterLink>
    </header>

    <p
      class="analytics-status"
      role="status"
      aria-live="polite"
    >
      {{ statusText }}
    </p>

    <template v-if="dashboard">
      <section
        class="analytics-overview"
        aria-labelledby="analytics-overview-title"
        data-testid="analytics-overview"
      >
        <h2
          id="analytics-overview-title"
          class="visually-hidden"
        >
          Overview
        </h2>
        <ul class="tile-grid">
          <li
            class="tile tile-featured"
            data-testid="analytics-tile-latest-value"
          >
            <h3>Latest Value</h3>
            <p class="tile-value">
              {{ dashboard.latestSnapshot.totalValueUsdDisplay }}
            </p>
            <p class="tile-copy">
              {{ latestSnapshotCopy(dashboard.latestSnapshot) }}
            </p>
            <p class="tile-copy">
              {{ pricingCaption(dashboard.valuation.pricing) }}
            </p>
            <p
              v-if="dashboard.valuation.pricesChangedSinceCapture"
              class="tile-copy tile-note"
            >
              {{ pricesChangedCopy }}
            </p>
          </li>
          <li
            class="tile"
            data-testid="analytics-tile-snapshot-window"
          >
            <h3>Snapshot Window</h3>
            <p class="tile-value">
              {{ dashboard.history.length }}
            </p>
            <p class="tile-copy">
              Showing the most recent persisted daily snapshots.
            </p>
          </li>
          <li
            class="tile"
            data-testid="analytics-tile-pricing-coverage"
          >
            <h3>Pricing Coverage</h3>
            <p class="tile-value">
              {{ dashboard.latestSnapshot.pricedGroups }}
            </p>
            <p class="tile-copy">
              Priced groups in the latest snapshot.
            </p>
          </li>
          <li
            class="tile"
            data-testid="analytics-tile-todays-snapshot"
          >
            <h3>Today's Snapshot</h3>
            <p class="tile-value tile-value-label">
              {{ snapshotStatusLabel(dashboard.snapshotStatus) }}
            </p>
            <p class="tile-copy">
              {{ snapshotStatusCopy(dashboard.snapshotStatus) }}
            </p>
          </li>
        </ul>
      </section>

      <section
        class="analytics-section"
        aria-labelledby="analytics-history-title"
        data-testid="analytics-history"
      >
        <h2 id="analytics-history-title">
          Recent Daily Value
        </h2>
        <p class="section-lede">
          Bounded server-side history from persisted daily collection snapshots.
        </p>
        <p
          v-if="historyRows.length === 0"
          class="empty-copy"
        >
          {{ historyEmptyMessage }}
        </p>
        <table
          v-else
          class="analytics-table"
        >
          <caption>Daily snapshots, newest first</caption>
          <thead>
            <tr>
              <th scope="col">
                Snapshot
              </th>
              <th scope="col">
                Total value
              </th>
              <th scope="col">
                Total copies
              </th>
              <th scope="col">
                Unique cards
              </th>
              <th scope="col">
                Missing pricing
              </th>
            </tr>
          </thead>
          <tbody>
            <tr
              v-for="snapshot in historyRows"
              :key="snapshot.snapshotDate"
            >
              <th scope="row">
                {{ snapshot.snapshotDateDisplay }}
              </th>
              <td>{{ snapshot.totalValueUsdDisplay }}</td>
              <td>{{ snapshot.totalCopies }}</td>
              <td>{{ snapshot.uniqueCards }}</td>
              <td>{{ missingPricing(snapshot) }}</td>
            </tr>
          </tbody>
        </table>
      </section>

      <div class="movement-grid">
        <AnalyticsMovementTable
          id-prefix="analytics-movers"
          title="Top Movers"
          lede="Biggest priced gains across the latest two stable daily snapshots."
          caption="Largest priced gains since the prior snapshot"
          :rows="dashboard.movers"
          :empty-message="movementEmptyMessage(dashboard.comparisonWindowReady)"
        />
        <AnalyticsMovementTable
          id-prefix="analytics-losers"
          title="Top Losers"
          lede="Biggest priced drops without fabricating deltas from unpriced rows."
          caption="Largest priced drops since the prior snapshot"
          :rows="dashboard.losers"
          :empty-message="movementEmptyMessage(dashboard.comparisonWindowReady)"
        />
      </div>

      <section
        class="analytics-section"
        aria-labelledby="analytics-concentration-title"
        data-testid="analytics-concentration"
      >
        <h2 id="analytics-concentration-title">
          Concentration
        </h2>
        <p class="section-lede">
          Top current positions by share of latest priced collection value.
        </p>
        <p
          v-if="dashboard.concentration.length === 0"
          class="empty-copy"
        >
          {{ concentrationEmptyMessage }}
        </p>
        <table
          v-else
          class="analytics-table"
        >
          <caption>Largest positions by share of the latest priced total</caption>
          <thead>
            <tr>
              <th scope="col">
                Position
              </th>
              <th scope="col">
                Share of total
              </th>
              <th scope="col">
                Current value
              </th>
            </tr>
          </thead>
          <tbody>
            <tr
              v-for="row in dashboard.concentration"
              :key="row.positionKey"
            >
              <th scope="row">
                <span class="position-name">{{ row.name }}</span>
                <span class="position-detail">{{ positionDetail(row) }}</span>
              </th>
              <td>{{ row.shareOfTotalDisplay }}</td>
              <td>{{ row.estimatedValueUsdDisplay }}</td>
            </tr>
          </tbody>
        </table>
      </section>
    </template>
  </section>
</template>

<style scoped>
.analytics-page {
  width: 100%;
  min-width: 0;
  align-self: start;
}

.analytics-header {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  justify-content: space-between;
  gap: 1rem 1.5rem;
}

.analytics-header h1 {
  max-width: none;
  font-size: clamp(2.1rem, 6vw, 3.5rem);
}

.analytics-status {
  margin: 1.5rem 0 0;
  color: var(--muted);
  overflow-wrap: anywhere;
}

.tile-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 14rem), 1fr));
  gap: 1rem;
  margin: 1.5rem 0 0;
  padding: 0;
  list-style: none;
}

.tile {
  min-width: 0;
  padding: 1.25rem;
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.tile-featured {
  border-color: var(--accent);
}

.tile h3 {
  margin: 0;
  color: var(--muted);
  font-size: 0.78rem;
  font-weight: 700;
  letter-spacing: 0.13em;
  text-transform: uppercase;
}

.tile-value {
  margin: 0.75rem 0 0;
  color: var(--text-strong);
  font-size: 1.9rem;
  font-weight: 650;
  font-variant-numeric: tabular-nums;
  overflow-wrap: anywhere;
}

.tile-featured .tile-value {
  color: var(--accent);
}

.tile-value-label {
  font-size: 1.4rem;
}

.tile-copy {
  margin: 0.5rem 0 0;
  color: var(--muted);
  font-size: 0.92rem;
  line-height: 1.5;
  overflow-wrap: anywhere;
}

.tile-note {
  color: var(--warning-text);
  font-weight: 650;
}

.movement-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 24rem), 1fr));
  gap: 0 2rem;
}

.analytics-page :deep(.analytics-section) {
  min-width: 0;
  margin-top: 2.5rem;
  padding-top: 1.5rem;
  border-top: 1px solid var(--border);
}

.analytics-page :deep(.section-lede),
.analytics-page :deep(.empty-copy) {
  margin: 0.5rem 0 0;
  color: var(--muted);
  line-height: 1.55;
}

.analytics-page :deep(.empty-copy) {
  margin-top: 1rem;
  padding: 1rem;
  border: 1px solid var(--border);
  border-radius: 0.55rem;
  color: var(--text);
  background: var(--surface-sunken);
}

.analytics-page :deep(.analytics-table) {
  width: 100%;
  margin-top: 1rem;
  border-collapse: collapse;
}

.analytics-page :deep(.analytics-table caption) {
  margin-bottom: 0.4rem;
  color: var(--muted);
  font-size: 0.9rem;
  text-align: start;
}

.analytics-page :deep(.analytics-table th),
.analytics-page :deep(.analytics-table td) {
  padding: 0.5rem;
  border-bottom: 1px solid var(--border);
  text-align: start;
  vertical-align: top;
  overflow-wrap: anywhere;
}

.analytics-page :deep(.analytics-table thead th) {
  color: var(--muted);
  font-size: 0.85rem;
  font-weight: 650;
}

.analytics-page :deep(.analytics-table tbody th) {
  color: var(--text-strong);
  font-weight: 600;
}

.analytics-page :deep(.analytics-table td) {
  font-variant-numeric: tabular-nums;
}

.analytics-page :deep(.position-name) {
  display: block;
}

.analytics-page :deep(.position-detail) {
  display: block;
  margin-top: 0.2rem;
  color: var(--muted);
  font-size: 0.82rem;
  font-weight: 400;
}

.analytics-page :deep(.delta-badge) {
  display: inline-block;
  padding: 0.15rem 0.6rem;
  border: 1px solid var(--border);
  border-radius: 999px;
  color: var(--muted);
  font-size: 0.85rem;
  font-weight: 700;
  white-space: nowrap;
}

.analytics-page :deep(.delta-gain) {
  border-color: var(--success);
  color: var(--success-text);
}

.analytics-page :deep(.delta-loss) {
  border-color: var(--danger);
  color: var(--danger-text);
}
</style>
