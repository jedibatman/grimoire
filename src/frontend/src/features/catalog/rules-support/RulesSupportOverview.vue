<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, useTemplateRef } from 'vue'
import { RouterLink } from 'vue-router'

import type { CatalogRulesSupportFormatSummary } from '@/api'
import { useFocusRecovery } from '@/shared/focusRecovery'

import BlockerList from './BlockerList.vue'
import FormatCounts from './FormatCounts.vue'
import { count, coveredPercent, loadingText } from './presentation'
import ProvenanceLine from './ProvenanceLine.vue'
import { rulesSupportFormatsQuery } from './queries'
import RulesSupportProblem from './RulesSupportProblem.vue'

const query = useQuery(rulesSupportFormatsQuery)

const result = computed(() => (query.data.value?.ok ? query.data.value.data : null))
const loading = computed(() => query.data.value === undefined && !query.isError.value)
const failure = computed(() => {
  if (query.isError.value) {
    return { problem: null }
  }
  const outcome = query.data.value
  return outcome && !outcome.ok ? { problem: outcome.problem } : null
})

const statusText = computed(() => {
  if (loading.value) {
    return loadingText
  }
  if (failure.value) {
    return query.isFetching.value ? 'Checking rules support again…' : 'Rules support could not be shown.'
  }
  return result.value ? `Showing rules support for ${String(result.value.formats.length)} formats.` : ''
})

/** Bar segment widths, in percent; the bar only repeats counts shown as text. */
function segments(format: CatalogRulesSupportFormatSummary) {
  const legal = format.legal_cards
  const share = (value: number) => (legal > 0 ? (value / legal) * 100 : 0)
  return [
    { kind: 'verified', width: share(format.verified_cards) },
    { kind: 'covered', width: share(format.covered_cards - format.verified_cards) },
    { kind: 'not-supported', width: share(format.not_supported_cards) },
    { kind: 'stale', width: share(format.stale_cards) },
    { kind: 'not-assessed', width: share(format.not_assessed_cards) },
  ].filter((segment) => segment.width > 0)
}

const resultsRegion = useTemplateRef<HTMLElement>('results-region')
// Retry replaces the panel that holds it; keep focus in the results region.
useFocusRecovery(() => [loading.value, failure.value, result.value], resultsRegion, resultsRegion)

function retry(): void {
  void query.refetch()
}
</script>

<template>
  <section
    class="catalog-page"
    aria-labelledby="rules-support-title"
  >
    <header class="catalog-header">
      <h1
        id="rules-support-title"
        class="catalog-title"
        tabindex="-1"
      >
        Rules Support
      </h1>
      <p class="lede">
        How many of each format's legal cards the rules engine can play in a playtest, and what holds the rest back.
      </p>
      <ProvenanceLine
        v-if="result"
        :provenance="result.provenance"
      />
    </header>

    <p
      class="catalog-status"
      role="status"
      aria-live="polite"
    >
      {{ statusText }}
    </p>

    <div
      ref="results-region"
      class="results-region"
      tabindex="-1"
    >
      <RulesSupportProblem
        v-if="failure"
        :problem="failure.problem"
        :retrying="query.isFetching.value"
        @retry="retry"
      />

      <ul
        v-else-if="result"
        class="format-grid"
      >
        <li
          v-for="format in result.formats"
          :key="format.key"
        >
          <article
            class="format-card"
            :aria-labelledby="`format-${format.key}-title`"
          >
            <h2 :id="`format-${format.key}-title`">
              <RouterLink :to="{ name: 'rules-support-format', params: { format: format.key } }">
                {{ format.label }}
              </RouterLink>
            </h2>
            <p class="share">
              <strong>{{ coveredPercent(format.covered_cards, format.legal_cards) }}</strong> covered ·
              {{ count(format.verified_cards) }} verified
            </p>
            <div
              class="share-bar"
              aria-hidden="true"
            >
              <span
                v-for="segment in segments(format)"
                :key="segment.kind"
                :data-kind="segment.kind"
                :style="{ width: `${segment.width}%` }"
              />
            </div>
            <FormatCounts
              :counts="format"
              linked
            />
            <h3>Top missing capabilities</h3>
            <BlockerList
              :format="format.key"
              :blockers="format.top_capability_blockers"
              empty-text="No missing capabilities."
            />
            <h3>Other top blockers</h3>
            <BlockerList
              :format="format.key"
              :blockers="format.top_other_blockers"
              empty-text="No other blockers."
            />
          </article>
        </li>
      </ul>
    </div>
  </section>
</template>

<style scoped>
.results-region {
  margin-top: 1.5rem;
}

.results-region:focus-visible {
  outline-offset: 0.5rem;
}

.format-grid {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 1rem;
  margin: 0;
  padding: 0;
  list-style: none;
}

.format-card {
  height: 100%;
  min-width: 0;
  padding: clamp(1rem, 3vw, 1.25rem);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--surface);
  overflow-wrap: anywhere;
}

.format-card h2 {
  margin: 0;
  font-size: 1.35rem;
}

.format-card h2 a {
  display: inline-flex;
  min-height: 2.75rem;
  align-items: center;
}

.format-card h3 {
  margin: 1.25rem 0 0.4rem;
  font-size: 1rem;
}

.share {
  margin: 0.25rem 0 0;
}

.share strong {
  font-size: 1.5rem;
}

.share-bar {
  display: flex;
  height: 0.6rem;
  margin-top: 0.75rem;
  overflow: hidden;
  border: 1px solid var(--border);
  border-radius: 999px;
  background: var(--surface-sunken);
}

.share-bar [data-kind="verified"] {
  background: var(--success-text);
}

.share-bar [data-kind="covered"] {
  background: var(--success);
}

.share-bar [data-kind="not-supported"] {
  background: var(--warning);
}

.share-bar [data-kind="stale"] {
  background: var(--danger);
}

.share-bar [data-kind="not-assessed"] {
  background: var(--control-border);
}

@media (min-width: 48rem) {
  .format-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}

@media (min-width: 75rem) {
  .format-grid {
    grid-template-columns: repeat(3, minmax(0, 1fr));
  }
}
</style>
