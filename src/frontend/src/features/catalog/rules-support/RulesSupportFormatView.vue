<script setup lang="ts">
import { keepPreviousData, useQuery } from '@tanstack/vue-query'
import { computed, nextTick, useTemplateRef, watch, watchEffect } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'

import type { ApiProblem, CatalogRulesSupportCardStatus, CatalogRulesSupportListedCard } from '@/api'
import { useFocusRecovery } from '@/shared/focusRecovery'

import BlockerList from './BlockerList.vue'
import CardListPagination from './CardListPagination.vue'
import FormatCounts from './FormatCounts.vue'
import { count, coveredPercent, loadingText, tierLabels } from './presentation'
import ProvenanceLine from './ProvenanceLine.vue'
import QueryLink from './QueryLink.vue'
import { rulesSupportCardsQuery, rulesSupportFormatQuery } from './queries'
import RulesSupportProblem from './RulesSupportProblem.vue'
import {
  cardStatuses,
  effectiveStatus,
  formatRoute,
  isCanonicalRulesSupportQuery,
  pageRoute,
  parseRulesSupportQuery,
  statusLabels,
  statusRoute,
  toRulesSupportQuery,
  withoutBlockerRoute,
} from './urlState'

const route = useRoute()
const router = useRouter()

const format = computed(() => String(route.params['format'] ?? ''))
const state = computed(() => parseRulesSupportQuery(route.query))

// Keep the address canonical (not supported, no blocker, and page 1 omitted) without adding history.
watch(
  () => route.query,
  (current) => {
    if (route.name === 'rules-support-format' && !isCanonicalRulesSupportQuery(current)) {
      void router.replace({ name: 'rules-support-format', params: route.params, query: toRulesSupportQuery(state.value) })
    }
  },
  { immediate: true },
)

const formatQuery = useQuery(() => rulesSupportFormatQuery(format.value))
const cardsQuery = useQuery(() => ({
  ...rulesSupportCardsQuery(format.value, state.value),
  placeholderData: keepPreviousData,
}))

type Failure = { problem: ApiProblem | null } | null

function failureOf(query: typeof formatQuery | typeof cardsQuery): Failure {
  if (query.isError.value) {
    return { problem: null }
  }
  const outcome = query.data.value
  return outcome && !outcome.ok ? { problem: outcome.problem } : null
}

const formatData = computed(() => (formatQuery.data.value?.ok ? formatQuery.data.value.data : null))
const formatLoading = computed(() => formatQuery.data.value === undefined && !formatQuery.isError.value)
const formatFailure = computed(() => failureOf(formatQuery))

const cards = computed(() => (cardsQuery.data.value?.ok ? cardsQuery.data.value.data : null))
const cardsLoading = computed(() => cardsQuery.data.value === undefined && !cardsQuery.isError.value)
const cardsFailure = computed(() => failureOf(cardsQuery))
const refreshing = computed(() => cardsQuery.isPlaceholderData.value && cardsQuery.isFetching.value)

const currentStatus = computed(() => effectiveStatus(state.value))
const knownStatus = computed(() =>
  (cardStatuses as readonly string[]).includes(currentStatus.value) ? (currentStatus.value as CatalogRulesSupportCardStatus) : null,
)
const listHeading = computed(() => {
  const status = knownStatus.value
  if (status === null) {
    return 'Cards'
  }
  const words = statusLabels[status].split(' ').map((word) => word[0]?.toUpperCase() + word.slice(1))
  return `${words.join(' ')} Cards`
})

const statusCounts = computed(() => {
  const counts = formatData.value?.format
  if (!counts) {
    return null
  }
  return {
    not_supported: counts.not_supported_cards,
    covered: counts.covered_cards,
    verified: counts.verified_cards,
    stale: counts.stale_cards,
    not_assessed: counts.not_assessed_cards,
  } satisfies Record<CatalogRulesSupportCardStatus, number>
})

/** The filtered blocker's label from the format's blockers, or its key when the format has no such blocker. */
const blockerLabel = computed(() => {
  const key = state.value.blocker
  const data = formatData.value
  const found = data ? [...data.capability_blockers, ...data.other_blockers].find((blocker) => blocker.key === key) : undefined
  return found?.label ?? key
})

const clearFilterTo = computed(() => formatRoute(format.value, { status: '', blocker: '', page: 1 }))

function cardTag(card: CatalogRulesSupportListedCard): string | null {
  if (card.assessment === 'stale') {
    return 'Stale'
  }
  if (card.assessment === 'not_assessed') {
    return 'Not assessed'
  }
  return card.tier === 'verified' ? tierLabels.verified : null
}

const statusText = computed(() => {
  if (formatLoading.value) {
    return loadingText
  }
  if (formatFailure.value) {
    return formatQuery.isFetching.value ? 'Checking rules support again…' : 'Rules support could not be shown.'
  }
  if (cardsLoading.value || refreshing.value) {
    return 'Loading cards…'
  }
  if (cardsFailure.value) {
    return cardsQuery.isFetching.value ? 'Checking the cards again…' : 'The cards could not be shown.'
  }
  const shown = cards.value?.data.length ?? 0
  if (shown === 0) {
    return 'No cards found.'
  }
  return `Showing ${String(shown)} ${shown === 1 ? 'card' : 'cards'} on page ${String(state.value.page)}.`
})

watchEffect(() => {
  if (formatData.value) {
    document.title = `${formatData.value.format.label} Rules Support · Grimoire`
  }
})

// Paging or choosing a blocker replaces the list under the activated link, so move focus to the
// list heading. A modifier click that opens another tab never arms this.
let focusListAfterChange = false
const listHeadingElement = useTemplateRef<HTMLElement>('list-heading')
function listChangeActivated(): void {
  focusListAfterChange = true
}
watch(
  () => [state.value.page, state.value.blocker, state.value.status],
  async () => {
    if (!focusListAfterChange) {
      return
    }
    focusListAfterChange = false
    await nextTick()
    // Script focus after a pointer click does not match :focus-visible by default; ask for it.
    listHeadingElement.value?.focus({ focusVisible: true })
  },
)

const pageRegion = useTemplateRef<HTMLElement>('page-region')
// Retry replaces the panel that holds it; keep focus in the page's results.
useFocusRecovery(
  () => [formatLoading.value, formatFailure.value, formatData.value, cardsLoading.value, cardsFailure.value, cards.value],
  pageRegion,
  pageRegion,
)

function retry(): void {
  for (const query of [formatQuery, cardsQuery]) {
    if (failureOf(query) !== null) {
      void query.refetch()
    }
  }
}

const retrying = computed(() => formatQuery.isFetching.value || cardsQuery.isFetching.value)
</script>

<template>
  <section
    class="catalog-page"
    aria-labelledby="format-title"
  >
    <header class="catalog-header">
      <RouterLink
        class="text-link back-link"
        :to="{ name: 'rules-support' }"
      >
        All Formats
      </RouterLink>
      <h1
        id="format-title"
        class="catalog-title"
        tabindex="-1"
      >
        {{ formatData ? `${formatData.format.label} Rules Support` : 'Format Rules Support' }}
      </h1>
      <ProvenanceLine
        v-if="formatData"
        :provenance="formatData.provenance"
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
      ref="page-region"
      class="page-region"
      tabindex="-1"
    >
      <RulesSupportProblem
        v-if="formatFailure"
        :problem="formatFailure.problem"
        :retrying="retrying"
        :clear-filter-to="clearFilterTo"
        @retry="retry"
      />

      <template v-else-if="formatData">
        <section
          class="panel"
          aria-labelledby="format-counts-title"
        >
          <h2 id="format-counts-title">
            Counts
          </h2>
          <p class="share">
            <strong>{{ coveredPercent(formatData.format.covered_cards, formatData.format.legal_cards) }}</strong> of
            {{ count(formatData.format.legal_cards) }} legal cards covered ·
            {{ count(formatData.format.verified_cards) }} verified
          </p>
          <FormatCounts
            :counts="formatData.format"
            :linked="false"
          />
        </section>

        <div class="blocker-groups">
          <section
            class="panel"
            aria-labelledby="capability-blockers-title"
          >
            <h2 id="capability-blockers-title">
              Missing Capabilities
            </h2>
            <BlockerList
              :format="format"
              :blockers="formatData.capability_blockers"
              :current-key="state.blocker"
              show-rules
              empty-text="No missing capabilities."
              @selected="listChangeActivated"
            />
          </section>
          <section
            class="panel"
            aria-labelledby="other-blockers-title"
          >
            <h2 id="other-blockers-title">
              Other Blockers
            </h2>
            <BlockerList
              :format="format"
              :blockers="formatData.other_blockers"
              :current-key="state.blocker"
              empty-text="No other blockers."
              @selected="listChangeActivated"
            />
          </section>
        </div>

        <section
          class="panel card-list-panel"
          aria-labelledby="card-list-title"
        >
          <h2
            id="card-list-title"
            ref="list-heading"
            tabindex="-1"
          >
            {{ listHeading }}
          </h2>

          <nav
            class="status-nav"
            aria-label="Card status"
          >
            <ul>
              <li
                v-for="status in cardStatuses"
                :key="status"
              >
                <QueryLink
                  :to="statusRoute(format, state, status)"
                  :current="status === currentStatus"
                >
                  {{ statusLabels[status] }}<template v-if="statusCounts">
                    ({{ count(statusCounts[status]) }})
                  </template>
                </QueryLink>
              </li>
            </ul>
          </nav>

          <div
            v-if="state.blocker"
            class="filter-chips"
            role="group"
            aria-label="Active filter"
          >
            <span class="filter-chip">
              Blocker: {{ blockerLabel }}
              <QueryLink
                class="filter-chip-clear"
                :to="withoutBlockerRoute(format, state)"
                aria-label="Remove blocker filter"
                @navigated="listChangeActivated"
              >
                Remove
              </QueryLink>
            </span>
          </div>

          <p
            v-if="cardsLoading"
            class="muted"
          >
            Loading cards…
          </p>

          <RulesSupportProblem
            v-else-if="cardsFailure"
            :problem="cardsFailure.problem"
            :retrying="retrying"
            :clear-filter-to="clearFilterTo"
            :heading-level="3"
            @retry="retry"
          />

          <div
            v-else-if="cards && cards.data.length === 0"
            class="empty"
          >
            <p v-if="state.page > 1">
              This page is past the end of the list.
            </p>
            <p v-else-if="state.blocker">
              No not-supported {{ formatData.format.label }} cards have this blocker.
            </p>
            <p v-else>
              No {{ formatData.format.label }} cards have this status.
            </p>
          </div>

          <template v-else-if="cards">
            <p class="list-context">
              {{ count(cards.meta.total_entries) }} {{ cards.meta.total_entries === 1 ? 'card' : 'cards' }} · Page
              {{ cards.meta.page }} of {{ Math.max(cards.meta.total_pages, 1) }}
            </p>
            <ol
              class="card-list"
              :class="{ 'is-refreshing': refreshing }"
              :aria-busy="refreshing ? 'true' : undefined"
            >
              <li
                v-for="card in cards.data"
                :key="card.oracle_card_id"
              >
                <RouterLink :to="{ name: 'catalog-card', params: { id: card.oracle_card_id } }">
                  {{ card.name }}
                </RouterLink>
                <span
                  v-if="cardTag(card)"
                  class="tag"
                  :data-tier="card.tier"
                >{{ cardTag(card) }}</span>
                <span
                  v-if="card.blockers.length > 0"
                  class="card-blockers"
                >{{ card.blockers.map((blocker) => blocker.label).join(' · ') }}</span>
              </li>
            </ol>
            <CardListPagination
              :page="state.page"
              :has-more="cards.meta.has_more"
              :page-to="(page) => pageRoute(format, state, page)"
              @paged="listChangeActivated"
            />
          </template>
        </section>
      </template>
    </div>
  </section>
</template>

<style scoped>
.back-link {
  margin: 0 0 1rem;
}

.page-region {
  margin-top: 1.5rem;
}

.page-region:focus-visible {
  outline-offset: 0.5rem;
}

.panel {
  min-width: 0;
  margin-top: 1.5rem;
  padding: clamp(1rem, 3vw, 1.5rem);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--surface);
  overflow-wrap: anywhere;
}

.page-region > .panel:first-child {
  margin-top: 0;
}

.panel h2 {
  margin: 0 0 0.5rem;
  font-size: 1.35rem;
}

.share strong {
  font-size: 1.5rem;
}

.blocker-groups {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  column-gap: 1.5rem;
}

.status-nav ul {
  display: flex;
  flex-wrap: wrap;
  gap: 0.25rem 1rem;
  margin: 0.5rem 0 0;
  padding: 0;
  list-style: none;
}

.status-nav a {
  display: inline-flex;
  min-height: 2.75rem;
  align-items: center;
}

.status-nav a[aria-current="page"] {
  color: var(--text-strong);
  font-weight: 700;
  text-decoration-thickness: 0.15em;
}

.filter-chips {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem;
  margin-top: 1rem;
}

.filter-chip {
  display: inline-flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.5rem;
  min-height: 2.75rem;
  max-width: 100%;
  padding: 0.4rem 0.8rem;
  border: 1px solid var(--control-border);
  border-radius: 0.45rem;
  overflow-wrap: anywhere;
}

.filter-chip-clear {
  display: inline-flex;
  min-height: 2.75rem;
  align-items: center;
  font-weight: 700;
}

.muted,
.list-context,
.empty p {
  color: var(--muted);
}

.list-context {
  margin: 1rem 0 0;
}

.card-list {
  display: grid;
  gap: 0.25rem;
  margin: 0.75rem 0 0;
  padding-inline-start: 1.5rem;
  transition: opacity 150ms ease-out;
}

.card-list.is-refreshing {
  opacity: 0.45;
}

.card-list li {
  min-width: 0;
}

.card-list a {
  display: inline-flex;
  min-height: 2.75rem;
  align-items: center;
  font-weight: 650;
}

.tag {
  margin-inline-start: 0.5rem;
  padding: 0.1rem 0.45rem;
  border: 1px solid var(--control-border);
  border-radius: 0.35rem;
  font-size: 0.78rem;
  font-weight: 700;
  letter-spacing: 0.06em;
  text-transform: uppercase;
}

.tag[data-tier="verified"] {
  border-color: var(--success);
}

.card-blockers {
  display: block;
  color: var(--muted);
  font-size: 0.9rem;
}

@media (min-width: 48rem) {
  .blocker-groups {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}

@media (prefers-reduced-motion: reduce) {
  .card-list {
    transition: none;
  }
}
</style>
