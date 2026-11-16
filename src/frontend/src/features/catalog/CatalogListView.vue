<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, nextTick, ref, useTemplateRef, watch } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'

import { useFocusRecovery } from '@/shared/focusRecovery'

import CatalogProblem from './CatalogProblem.vue'
import ProbeNote from './ProbeNote.vue'
import { catalogListQuery } from './queries'
import { isCanonicalCatalogQuery, parseCatalogQuery, toCatalogQuery } from './urlState'

const route = useRoute()
const router = useRouter()

const state = computed(() => parseCatalogQuery(route.query))
const { data, isError, isFetching, isPending, refetch } = useQuery(() =>
  catalogListQuery(state.value),
)

const draft = ref(state.value.q)
let focusResultsAfterPaging = false
const resultsRegion = useTemplateRef<HTMLElement>('results-region')

// Keep the address canonical (defaults omitted, malformed page dropped) without adding history.
watch(
  () => route.query,
  (current) => {
    if (route.name === 'catalog' && !isCanonicalCatalogQuery(current)) {
      void router.replace({ name: 'catalog', query: toCatalogQuery(state.value) })
    }
  },
  { immediate: true },
)

watch(
  () => state.value.q,
  (q) => {
    draft.value = q
    focusResultsAfterPaging = false
  },
)

// Paging replaces the list under the activated link, so move focus to the results region. Only
// pagination does this; a search keeps focus in the search form.
// RouterLink's own click handler runs first and calls preventDefault only when it navigates in-app,
// so modifier clicks (new tab or window) never arm the focus move.
function pageLinkActivated(event: MouseEvent) {
  focusResultsAfterPaging = event.defaultPrevented
}

watch(
  () => state.value.page,
  async () => {
    if (!focusResultsAfterPaging) {
      return
    }
    focusResultsAfterPaging = false
    await nextTick()
    resultsRegion.value?.focus()
  },
)

const outcome = computed(() => data.value)
// A list request has no resource identity, so a bare 404 means the route is missing, not a card.
const problem = computed(() => {
  if (!outcome.value || outcome.value.ok) {
    return null
  }
  const found = outcome.value.problem
  return found.kind === 'not-found' ? { ...found, kind: 'unexpected' as const } : found
})
const page = computed(() => (outcome.value?.ok ? outcome.value.data : null))
const showProblem = computed(() => isError.value || problem.value !== null)

const statusText = computed(() => {
  if (isPending.value) {
    return 'Loading catalog…'
  }
  if (showProblem.value) {
    return isFetching.value ? 'Checking the catalog again…' : 'The catalog could not be shown.'
  }
  const cards = page.value?.data.length ?? 0
  if (cards === 0) {
    return 'No cards found.'
  }
  const subject = state.value.q ? ` for “${state.value.q}”` : ''
  return `Showing ${cards} ${cards === 1 ? 'card' : 'cards'}${subject} on page ${state.value.page}.`
})

function search() {
  void router.push({ name: 'catalog', query: toCatalogQuery({ q: draft.value, page: 1 }) })
}

// Retry, Start Over, and Return To Catalog replace the panel that holds them; keep focus in the
// results region instead of letting it fall to the page body.
useFocusRecovery(
  () => [isPending.value, showProblem.value, page.value],
  resultsRegion,
  resultsRegion,
)

function retry() {
  void refetch()
}
</script>

<template>
  <section
    class="catalog-page"
    aria-labelledby="catalog-title"
  >
    <header class="catalog-header">
      <p class="eyebrow">
        Bootstrap Probe
      </p>
      <h1
        id="catalog-title"
        class="catalog-title"
        tabindex="-1"
      >
        Catalog
      </h1>
      <ProbeNote />
    </header>

    <form
      class="search-form"
      role="search"
      aria-label="Catalog"
      @submit.prevent="search"
    >
      <label for="catalog-search">Search card names</label>
      <div class="search-row">
        <input
          id="catalog-search"
          v-model="draft"
          type="search"
          name="q"
          maxlength="200"
          autocomplete="off"
          spellcheck="false"
        >
        <button
          type="submit"
          class="button"
        >
          Search
        </button>
      </div>
    </form>

    <div
      ref="results-region"
      class="results-region"
      role="region"
      aria-label="Catalog results"
      tabindex="-1"
    >
      <p
        id="catalog-status"
        class="catalog-status"
        role="status"
        aria-live="polite"
      >
        {{ statusText }}
      </p>

      <CatalogProblem
        v-if="!isPending && showProblem"
        :problem="isError ? null : problem"
        :retrying="isFetching"
        @retry="retry"
      />

      <section
        v-else-if="page && page.data.length === 0"
        class="empty-panel"
        aria-labelledby="catalog-empty-title"
      >
        <h2 id="catalog-empty-title">
          No Cards Found
        </h2>
        <p v-if="state.page > 1">
          This page is past the end of the results.
        </p>
        <p v-else-if="state.q">
          No catalog card names match “{{ state.q }}”. Try a shorter or different search.
        </p>
        <p v-else>
          The connected catalog has no cards to show.
        </p>
        <RouterLink
          v-if="state.page > 1 || state.q"
          class="text-link"
          :to="{ name: 'catalog' }"
        >
          Start Over
        </RouterLink>
      </section>

      <section
        v-else-if="page"
        aria-labelledby="catalog-results-title"
      >
        <h2
          id="catalog-results-title"
          class="results-title"
        >
          Results
          <span class="results-context">
            Page {{ state.page }}<template v-if="state.q"> · “{{ state.q }}”</template>
          </span>
        </h2>

        <ol class="card-results">
          <li
            v-for="card in page.data"
            :key="card.id"
            class="card-result"
          >
            <RouterLink
              class="card-link"
              :to="{ name: 'catalog-card', params: { id: card.id } }"
            >
              {{ card.name }}
            </RouterLink>
            <p
              v-if="card.faceNames.length > 1"
              class="card-meta"
            >
              {{ card.faceNames.join(' // ') }}
            </p>
            <p
              v-if="card.featuredPrint"
              class="card-meta"
            >
              {{ card.featuredPrint.setName }} ({{ card.featuredPrint.setCode.toUpperCase() }})
              #{{ card.featuredPrint.collectorNumber }}
            </p>
          </li>
        </ol>

        <nav
          class="pagination"
          aria-label="Catalog pages"
        >
          <RouterLink
            v-if="state.page > 1"
            :to="{ name: 'catalog', query: toCatalogQuery({ q: state.q, page: state.page - 1 }) }"
            rel="prev"
            @click="pageLinkActivated"
          >
            Previous Page
          </RouterLink>
          <span aria-current="page">Page {{ state.page }}</span>
          <RouterLink
            v-if="page.meta.hasMore"
            :to="{ name: 'catalog', query: toCatalogQuery({ q: state.q, page: state.page + 1 }) }"
            rel="next"
            @click="pageLinkActivated"
          >
            Next Page
          </RouterLink>
        </nav>
      </section>
    </div>
  </section>
</template>

<style scoped>
.search-form {
  display: grid;
  gap: 0.5rem;
  margin-top: 2rem;
}

.search-form label {
  font-weight: 650;
}

.search-row {
  display: flex;
  flex-wrap: wrap;
  gap: 0.75rem;
}

.search-row input {
  flex: 1 1 14rem;
  min-width: 0;
}

.results-region {
  margin-top: 1.5rem;
}

.results-region:focus-visible {
  outline-offset: 0.5rem;
}

.results-title {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  gap: 0.5rem 1rem;
  margin: 1.5rem 0 1rem;
}

.results-context {
  color: var(--muted);
  font-family: inherit;
  font-size: 1rem;
  overflow-wrap: anywhere;
}

.card-results {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(min(100%, 16rem), 1fr));
  gap: 1rem;
  margin: 0;
  padding: 0;
  list-style: none;
}

.card-result {
  min-width: 0;
  padding: 1rem 1.1rem;
  border: 1px solid var(--border);
  border-radius: 0.55rem;
  background: var(--surface);
}

.card-link {
  font-size: 1.1rem;
  font-weight: 700;
  overflow-wrap: anywhere;
}

.card-meta {
  margin: 0.4rem 0 0;
  color: var(--muted);
  font-size: 0.9rem;
  overflow-wrap: anywhere;
}

.empty-panel {
  margin-top: 1.5rem;
}

.empty-panel p {
  overflow-wrap: anywhere;
}

.pagination {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 1rem;
  margin-top: 1.5rem;
}

.pagination [aria-current="page"] {
  color: var(--muted);
}
</style>
