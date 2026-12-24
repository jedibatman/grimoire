<script lang="ts">
/** How many decks the start page lists, from the top of the deck list read. */
export const homeDeckCount = 5
</script>

<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, useTemplateRef } from 'vue'
import { RouterLink } from 'vue-router'

import type { ApiProblem } from '@/api'
import { dateLabel, formatLabel } from '@/shared/deckLabels'
import { useFocusRecovery } from '@/shared/focusRecovery'
import { formatCount } from '@/shared/numbers'
import { collectionListQuery, deckListQuery, useOwner } from '@/shared/ownerQueries'

// The start page reads what the collection list and the deck list read, under their cache keys, so
// either list opens from the answer already here. Returning to the tab does not read again: that
// would download the whole collection for three numbers.
const owner = useOwner()

const collection = useQuery(() => ({
  ...collectionListQuery(owner.value, 'name_identity'),
  enabled: owner.value !== '',
  refetchOnWindowFocus: false,
}))
const deckList = useQuery(() => ({
  ...deckListQuery(owner.value),
  enabled: owner.value !== '',
  refetchOnWindowFocus: false,
}))

/**
 * The problems a second read does not mend: a session that has ended, and a collection or deck
 * store that is not set up. The full page explains them, so the section only links there.
 */
const notRetryable: readonly ApiProblem['kind'][] = ['unauthenticated', 'collection-unavailable', 'decks-unavailable']

/** Whether trying again can help; a failure with no classified problem (a transport error) can. */
function canRetry(problem: ApiProblem | null): boolean {
  return problem === null || !notRetryable.includes(problem.kind)
}

const collectionProblem = computed(() => (collection.data.value?.ok === false ? collection.data.value.problem : null))
const collectionFailed = computed(() => collection.isError.value || collectionProblem.value !== null)
const collectionCanRetry = computed(() => canRetry(collectionProblem.value))
const stats = computed(() => {
  const outcome = collection.data.value
  return outcome?.ok ? outcome.data.meta.stats : null
})
/** A dash when no card is priced: the server formats that total as "$0.00", which reads as a value. */
const collectionValue = computed(() =>
  stats.value === null || stats.value.priced_groups === 0 ? '—' : (stats.value.total_value_usd_display ?? '—'),
)

const deckProblem = computed(() => (deckList.data.value?.ok === false ? deckList.data.value.problem : null))
const decksFailed = computed(() => deckList.isError.value || deckProblem.value !== null)
const decksCanRetry = computed(() => canRetry(deckProblem.value))
const decks = computed(() => {
  const outcome = deckList.data.value
  return outcome?.ok ? outcome.data.decks.slice(0, homeDeckCount) : null
})

const statusText = computed(() => {
  if ((!collectionFailed.value && stats.value === null) || (!decksFailed.value && decks.value === null)) {
    return 'Loading your collection and decks…'
  }
  if (collectionFailed.value && collection.isFetching.value) {
    return 'Checking your collection totals again…'
  }
  if (decksFailed.value && deckList.isFetching.value) {
    return 'Checking your decks again…'
  }
  if (collectionFailed.value && decksFailed.value) {
    return 'Your collection totals and decks could not be shown.'
  }
  if (collectionFailed.value) {
    return 'Your collection totals could not be shown.'
  }
  return decksFailed.value ? 'Your decks could not be shown.' : ''
})

// Retry leaves when its read brings the section back, and when the answer is a problem a second
// read cannot mend. If the button held focus, focus moves to the section's heading instead of
// falling to the page. Retry is never `disabled`, so it keeps focus while its read is in flight
// and when that read fails again.
const collectionSection = useTemplateRef<HTMLElement>('collection-section')
const collectionHeading = useTemplateRef<HTMLElement>('collection-heading')
const decksSection = useTemplateRef<HTMLElement>('decks-section')
const decksHeading = useTemplateRef<HTMLElement>('decks-heading')

useFocusRecovery(() => [collectionFailed.value, collectionCanRetry.value], collectionSection, collectionHeading)
useFocusRecovery(() => [decksFailed.value, decksCanRetry.value], decksSection, decksHeading)

function retryCollection(): void {
  if (!collection.isFetching.value) {
    void collection.refetch()
  }
}

function retryDecks(): void {
  if (!deckList.isFetching.value) {
    void deckList.refetch()
  }
}
</script>

<template>
  <section
    class="home-page"
    aria-labelledby="home-title"
  >
    <div class="home-header">
      <div>
        <p class="eyebrow">
          Grimoire
        </p>
        <h1
          id="home-title"
          tabindex="-1"
        >
          Home
        </h1>
        <p class="lede">
          Your collection and decks at a glance.
        </p>
      </div>
      <div class="home-actions">
        <RouterLink
          class="button"
          :to="{ name: 'catalog', query: { acquisition_context: 'single_card' } }"
        >
          Add Cards
        </RouterLink>
        <RouterLink
          class="button button-secondary"
          :to="{ name: 'deck-new' }"
        >
          New Deck
        </RouterLink>
      </div>
    </div>

    <p
      class="home-status"
      role="status"
      aria-live="polite"
    >
      {{ statusText }}
    </p>

    <section
      ref="collection-section"
      class="home-section"
      aria-labelledby="home-collection-title"
    >
      <h2
        id="home-collection-title"
        ref="collection-heading"
        tabindex="-1"
      >
        Collection
      </h2>
      <div
        v-if="collectionFailed"
        class="home-state"
      >
        <h3>Collection Totals Not Loaded</h3>
        <p v-if="collectionCanRetry">
          This is usually temporary.
        </p>
        <button
          v-if="collectionCanRetry"
          type="button"
          class="button button-secondary"
          :aria-disabled="collection.isFetching.value ? 'true' : undefined"
          @click="retryCollection"
        >
          Retry
        </button>
        <!-- Trying again would not help: the full page says what will. -->
        <p v-if="!collectionCanRetry">
          The collection page says what to do next.
        </p>
        <RouterLink
          v-if="!collectionCanRetry"
          class="text-link"
          :to="{ name: 'collection' }"
        >
          Open Collection
        </RouterLink>
      </div>
      <div
        v-else-if="stats && stats.total_copies === 0"
        class="home-state"
      >
        <h3>No Cards Yet</h3>
        <p>Your collection is empty. Add cards from the catalog, or import a ManaBox export or a Grimoire backup.</p>
        <RouterLink
          class="text-link"
          :to="{ name: 'collection-import-export' }"
        >
          Import Cards
        </RouterLink>
      </div>
      <dl
        v-else-if="stats"
        class="home-stats"
      >
        <div class="home-stat">
          <dt>Total Copies</dt>
          <dd>{{ formatCount(stats.total_copies) }}</dd>
        </div>
        <div class="home-stat">
          <dt>Different Cards</dt>
          <dd>{{ formatCount(stats.different_cards) }}</dd>
        </div>
        <div class="home-stat">
          <dt>Collection Value</dt>
          <dd>{{ collectionValue }}</dd>
        </div>
      </dl>
      <RouterLink
        v-if="(collectionFailed && collectionCanRetry) || stats"
        class="text-link"
        :to="{ name: 'collection' }"
      >
        Open Collection
      </RouterLink>
    </section>

    <section
      ref="decks-section"
      class="home-section"
      aria-labelledby="home-decks-title"
    >
      <h2
        id="home-decks-title"
        ref="decks-heading"
        tabindex="-1"
      >
        Your Decks
      </h2>
      <div
        v-if="decksFailed"
        class="home-state"
      >
        <h3>Decks Not Loaded</h3>
        <p v-if="decksCanRetry">
          This is usually temporary.
        </p>
        <button
          v-if="decksCanRetry"
          type="button"
          class="button button-secondary"
          :aria-disabled="deckList.isFetching.value ? 'true' : undefined"
          @click="retryDecks"
        >
          Retry
        </button>
        <!-- Trying again would not help: the full page says what will. -->
        <p v-if="!decksCanRetry">
          The deck list says what to do next.
        </p>
        <RouterLink
          v-if="!decksCanRetry"
          class="text-link"
          :to="{ name: 'decks' }"
        >
          All Decks
        </RouterLink>
      </div>
      <div
        v-else-if="decks && decks.length === 0"
        class="home-state"
      >
        <h3>No Decks Yet</h3>
        <p>Create a deck to start building from the catalog, or paste a deck list when you create it.</p>
      </div>
      <ul
        v-else-if="decks"
        class="home-decks"
      >
        <li
          v-for="deck in decks"
          :key="deck.id"
          class="home-deck"
        >
          <RouterLink :to="{ name: 'deck', params: { id: deck.id } }">
            {{ deck.name }}
          </RouterLink>
          <p class="home-deck-meta">
            {{ formatLabel(deck.format) }} · Updated {{ dateLabel(deck.updatedAt) }}
          </p>
        </li>
      </ul>
      <RouterLink
        v-if="(decksFailed && decksCanRetry) || decks"
        class="text-link"
        :to="{ name: 'decks' }"
      >
        All Decks
      </RouterLink>
    </section>
  </section>
</template>

<style scoped>
/* A grid item of the main landmark: without this, a long deck name widens the page. */
.home-page {
  width: 100%;
  min-width: 0;
}

.home-header {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  justify-content: space-between;
  gap: var(--space-lg);
}

.home-actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-md);
}

.home-status {
  margin: var(--space-lg) 0 0;
  color: var(--muted);
}

.home-section {
  margin-top: var(--space-xxl);
}

.home-section h2 {
  margin: 0;
}

.home-stats {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 15rem), 1fr));
  gap: var(--space-lg);
  margin: var(--space-lg) 0 0;
}

.home-decks {
  display: grid;
  gap: var(--space-lg);
  margin: var(--space-lg) 0 0;
  padding: 0;
  list-style: none;
}

.home-state,
.home-stat,
.home-deck {
  min-width: 0;
  padding: var(--pad-panel);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.home-state {
  margin-top: var(--space-lg);
}

.home-state h3 {
  margin-top: 0;
}

.home-stat dt {
  color: var(--muted);
  font-size: var(--type-xs);
  font-weight: var(--weight-strong);
  letter-spacing: var(--tracking-eyebrow);
  text-transform: uppercase;
}

.home-stat dd {
  margin: var(--space-md) 0 0;
  color: var(--text-strong);
  font-size: var(--type-stat);
  font-weight: var(--weight-strong);
  overflow-wrap: anywhere;
}

.home-deck a {
  font-weight: var(--weight-strong);
  overflow-wrap: anywhere;
}

.home-deck-meta {
  margin: var(--space-xs) 0 0;
  color: var(--muted);
}
</style>
