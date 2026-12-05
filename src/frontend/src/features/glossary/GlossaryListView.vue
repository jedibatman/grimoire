<script setup lang="ts">
import { computed, onBeforeUnmount, ref, useTemplateRef, watch } from 'vue'
import { RouterLink, useRoute, useRouter, type RouteLocationRaw } from 'vue-router'

import { isGlossaryEngineStatus, isGlossaryKind, maxGlossarySearchCodePoints } from '@/api'
import { useFocusRecovery } from '@/shared/focusRecovery'

import GlossaryProblem from './GlossaryProblem.vue'
import MechanicStatusBadge from './MechanicStatusBadge.vue'
import {
  coverageText,
  editionText,
  engineStatusLabels,
  engineStatusOrder,
  kindChoices,
  kindLabels,
  matchLabels,
  rulesStateCopy,
} from './presentation'
import {
  emptyGlossaryListState,
  glossarySearchTooLong,
  isCanonicalGlossaryQuery,
  isFiltered,
  parseGlossaryQuery,
  toGlossaryQuery,
  type GlossaryListState,
} from './urlState'
import { useMechanicList } from './useGlossary'

/** Typing waits this long before it replaces the address, so the URL changes at most this often. */
const searchDebounceMs = 300

const route = useRoute()
const router = useRouter()

const state = computed(() => parseGlossaryQuery(route.query))
const tooLong = computed(() => glossarySearchTooLong(state.value.q))

function replaceState(next: GlossaryListState): void {
  void router.replace({ name: 'glossary', query: toGlossaryQuery(next) })
}

// Keep the address canonical (blanks omitted, unknown kind or status dropped) without adding history.
watch(
  () => route.query,
  (current) => {
    if (route.name === 'glossary' && !isCanonicalGlossaryQuery(current)) {
      replaceState(state.value)
    }
  },
  { immediate: true },
)

const draft = ref(state.value.q)
let searchTimer: ReturnType<typeof setTimeout> | undefined
watch(
  () => state.value.q,
  (q) => {
    // Typing a trailing space must not be undone by the debounced replace landing.
    if (draft.value.trim() !== q) {
      draft.value = q
    }
  },
)
watch(draft, (value) => {
  clearTimeout(searchTimer)
  if (value.trim() === state.value.q) {
    return
  }
  searchTimer = setTimeout(() => replaceState({ ...state.value, q: value }), searchDebounceMs)
})

function submitSearch(): void {
  clearTimeout(searchTimer)
  replaceState({ ...state.value, q: draft.value })
}

function chooseKind(event: Event): void {
  clearTimeout(searchTimer)
  const value = (event.target as HTMLInputElement).value
  replaceState({ ...state.value, q: draft.value, kind: isGlossaryKind(value) ? value : '' })
}

function chooseStatus(event: Event): void {
  clearTimeout(searchTimer)
  const value = (event.target as HTMLSelectElement).value
  replaceState({ ...state.value, q: draft.value, status: isGlossaryEngineStatus(value) ? value : '' })
}

onBeforeUnmount(() => clearTimeout(searchTimer))

const { data, isError, isFetching, isPending, isPlaceholderData, refetch } = useMechanicList(state)

// A list has no resource identity, so a bare 404 means the route is missing, not a mechanic. A
// previous search's failure kept as placeholder data is not shown while the new search loads.
const problem = computed(() => {
  const outcome = data.value
  if (!outcome || outcome.ok || isPlaceholderData.value) {
    return null
  }
  return outcome.problem.kind === 'not-found' ? { ...outcome.problem, kind: 'unexpected' as const } : outcome.problem
})
const result = computed(() => (data.value?.ok ? data.value.data : null))
// Likewise a previous answer's rules state, while the new search loads.
const rulesState = computed(() => (isPlaceholderData.value ? null : (result.value?.meta.rules.state ?? null)))
const coverageAvailable = computed(() => result.value?.meta.coverage.state === 'available')
const edition = computed(() => (result.value && rulesState.value === 'available' ? editionText(result.value.meta.rules) : null))

const showProblem = computed(() => !tooLong.value && ((isError.value && !isPlaceholderData.value) || problem.value !== null))
const loading = computed(() => !tooLong.value && isPending.value)
const refreshing = computed(() => isPlaceholderData.value && isFetching.value)
// Only a previous list of mechanics stays on screen (dimmed) while a new search loads; a previous
// empty answer or rules state would describe the old search, so nothing replaces the status then.
const placeholderHidden = computed(
  () => isPlaceholderData.value && (result.value === null || result.value.data.length === 0 || result.value.meta.rules.state !== 'available'),
)
const filtered = computed(() => isFiltered(state.value))

const statusText = computed(() => {
  if (tooLong.value) {
    return 'The search text is too long.'
  }
  if (loading.value) {
    return 'Loading the glossary. The first read after a catalog import can take a moment while coverage counts are prepared.'
  }
  if (refreshing.value) {
    return 'Loading the glossary…'
  }
  if (showProblem.value) {
    return isFetching.value ? 'Checking the glossary again…' : 'The glossary could not be shown.'
  }
  if (rulesState.value !== null && rulesState.value !== 'available') {
    return `${rulesStateCopy[rulesState.value].heading}.`
  }
  const count = result.value?.data.length ?? 0
  if (count === 0) {
    return filtered.value ? 'No mechanics match this search.' : 'No mechanics are in this rules edition.'
  }
  const noun = count === 1 ? 'mechanic' : 'mechanics'
  return filtered.value ? `${count} ${noun} ${count === 1 ? 'matches' : 'match'} this search.` : `${count} ${noun}.`
})

function detailTo(id: string): RouteLocationRaw {
  return { name: 'glossary-mechanic', params: { id }, query: toGlossaryQuery(state.value) }
}

const clearTo: RouteLocationRaw = { name: 'glossary', query: toGlossaryQuery(emptyGlossaryListState) }

const resultsRegion = useTemplateRef<HTMLElement>('results-region')
// Retry and Clear replace the panel that holds them; keep focus in the results region.
useFocusRecovery(() => [loading.value, showProblem.value, result.value, tooLong.value], resultsRegion, resultsRegion)
</script>

<template>
  <section
    class="catalog-page glossary-page"
    aria-labelledby="glossary-title"
  >
    <header>
      <h1
        id="glossary-title"
        class="catalog-title"
        tabindex="-1"
      >
        Glossary
      </h1>
      <p class="lede">
        The keyword abilities and keyword actions of the loaded rules edition, and how far the rules engine supports each.
      </p>
      <p
        v-if="edition"
        class="edition"
      >
        {{ edition }}
      </p>
    </header>

    <form
      class="glossary-controls"
      role="search"
      aria-label="Glossary"
      @submit.prevent="submitSearch"
    >
      <div class="control control-search">
        <label for="glossary-search">Search mechanics</label>
        <input
          id="glossary-search"
          v-model="draft"
          type="search"
          name="q"
          :maxlength="maxGlossarySearchCodePoints"
          autocomplete="off"
          spellcheck="false"
          :aria-invalid="tooLong ? 'true' : undefined"
          :aria-describedby="tooLong ? 'glossary-search-hint glossary-search-error' : 'glossary-search-hint'"
        >
        <p
          id="glossary-search-hint"
          class="field-hint"
        >
          Searches names, catalog keywords, rule numbers, and rule text, up to 100 characters.
        </p>
      </div>

      <fieldset class="control kind-choice">
        <legend>Kind</legend>
        <label
          v-for="choice in kindChoices"
          :key="choice.value"
          class="kind-option"
        >
          <input
            type="radio"
            name="kind"
            :value="choice.value"
            :checked="state.kind === choice.value"
            @change="chooseKind"
          >
          {{ choice.label }}
        </label>
      </fieldset>

      <div class="control">
        <label for="glossary-status">Engine status</label>
        <select
          id="glossary-status"
          name="status"
          :value="state.status"
          @change="chooseStatus"
        >
          <option value="">
            Any engine status
          </option>
          <option
            v-for="status in engineStatusOrder"
            :key="status"
            :value="status"
          >
            {{ engineStatusLabels[status] }}
          </option>
        </select>
      </div>
    </form>

    <div
      ref="results-region"
      class="results-region"
      role="region"
      aria-label="Glossary results"
      tabindex="-1"
      :aria-busy="refreshing ? 'true' : 'false'"
    >
      <p
        class="catalog-status"
        role="status"
        aria-live="polite"
        data-testid="glossary-status"
      >
        {{ statusText }}
      </p>

      <section
        v-if="tooLong"
        class="problem-panel"
        aria-labelledby="glossary-too-long-title"
      >
        <h2 id="glossary-too-long-title">
          Search Text Too Long
        </h2>
        <!-- Describes the search field while it shows, and the field is marked invalid. -->
        <p id="glossary-search-error">
          Search text can be at most 100 characters. Shorten the search and try again.
        </p>
        <RouterLink
          class="text-link"
          :to="clearTo"
        >
          Clear Search
        </RouterLink>
      </section>

      <GlossaryProblem
        v-else-if="!loading && showProblem"
        :problem="isError ? null : problem"
        :retrying="isFetching"
        @retry="refetch()"
      />

      <GlossaryProblem
        v-else-if="rulesState !== null && rulesState !== 'available'"
        :rules-state="rulesState"
        :retrying="isFetching"
        @retry="refetch()"
      />

      <section
        v-else-if="result && !placeholderHidden && result.data.length === 0"
        class="empty-panel"
        aria-labelledby="glossary-empty-title"
      >
        <h2 id="glossary-empty-title">
          No Mechanics Found
        </h2>
        <p v-if="filtered">
          No mechanic matches this search. Change the search text, kind, or engine status.
        </p>
        <p v-else>
          The loaded rules edition has no keyword abilities or keyword actions.
        </p>
        <RouterLink
          v-if="filtered"
          class="text-link"
          :to="clearTo"
        >
          Clear Search
        </RouterLink>
      </section>

      <section
        v-else-if="result && !placeholderHidden"
        aria-labelledby="glossary-results-title"
      >
        <h2
          id="glossary-results-title"
          class="results-title"
        >
          Mechanics
        </h2>
        <ul
          class="mechanic-results"
          :class="{ 'is-refreshing': refreshing }"
        >
          <li
            v-for="mechanic in result.data"
            :key="mechanic.id"
            class="mechanic"
          >
            <h3 class="mechanic-name">
              <RouterLink :to="detailTo(mechanic.id)">
                {{ mechanic.name }}
              </RouterLink>
            </h3>
            <dl class="mechanic-facts">
              <div>
                <dt>Kind</dt>
                <dd>{{ kindLabels[mechanic.kind] }}</dd>
              </div>
              <div>
                <dt>Rule</dt>
                <dd class="rule-number">
                  {{ mechanic.rule_number }}
                </dd>
              </div>
              <div>
                <dt>Engine status</dt>
                <dd><MechanicStatusBadge :status="mechanic.engine_status" /></dd>
              </div>
              <div>
                <dt>Coverage</dt>
                <dd>{{ coverageText(mechanic.coverage, coverageAvailable) }}</dd>
              </div>
              <div v-if="mechanic.match">
                <dt>Match</dt>
                <dd>{{ matchLabels[mechanic.match] }}</dd>
              </div>
            </dl>
          </li>
        </ul>
      </section>
    </div>
  </section>
</template>

<style scoped>
.edition {
  margin: var(--space-sm) 0 0;
  color: var(--muted);
  overflow-wrap: anywhere;
}

/* Controls stay above the results at every width. */
.glossary-controls {
  display: grid;
  gap: var(--space-lg);
  margin-top: var(--space-section);
}

@media (width >= 48rem) {
  .glossary-controls {
    grid-template-columns: minmax(0, 2fr) minmax(0, 1.4fr) minmax(0, 1fr);
    align-items: start;
  }
}

.control {
  display: grid;
  min-width: 0;
  gap: var(--space-xs);
}

.control > label,
.kind-choice legend {
  font-weight: var(--weight-label);
}

.control input[type="search"],
.control select {
  width: 100%;
  min-width: 0;
}

.kind-choice {
  margin: 0;
  padding: 0;
  border: 0;
}

.kind-choice legend {
  margin-bottom: var(--space-xs);
  padding: 0;
}

.kind-option {
  display: inline-flex;
  min-height: var(--control-height);
  align-items: center;
  gap: var(--space-xs);
  margin-inline-end: var(--space-lg);
}

.results-region {
  margin-top: var(--space-xxl);
}

.results-region:focus-visible {
  outline-offset: var(--focus-offset-region);
}

.results-title {
  margin: var(--space-lg) 0;
}

.mechanic-results {
  display: grid;
  gap: var(--space-md);
  margin: 0;
  padding: 0;
  list-style: none;
  transition: opacity var(--duration-fast) var(--ease-standard);
}

.mechanic-results.is-refreshing {
  opacity: 0.45;
}

.mechanic {
  min-width: 0;
  padding: var(--space-lg) var(--space-lg);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--surface);
}

.mechanic-name {
  margin: 0;
  font-family: inherit;
  font-size: var(--type-md);
  font-weight: var(--weight-strong);
  overflow-wrap: anywhere;
}

.mechanic-name a {
  display: inline-flex;
  min-height: var(--control-height);
  align-items: center;
}

.mechanic-facts {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(min(100%, 10rem), 1fr));
  gap: var(--space-sm) var(--space-lg);
  margin: var(--space-xxs) 0 0;
}

.mechanic-facts div {
  min-width: 0;
}

.mechanic-facts dt {
  color: var(--muted);
  font-size: var(--type-xs);
  letter-spacing: var(--tracking-caps);
  text-transform: uppercase;
}

.mechanic-facts dd {
  margin: var(--space-xxs) 0 0;
  overflow-wrap: anywhere;
}

.rule-number {
  font-variant-numeric: tabular-nums;
}

.empty-panel {
  margin-top: var(--space-xxl);
}

.empty-panel p {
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
  color: var(--muted);
  line-height: var(--leading-body);
}

@media (prefers-reduced-motion: reduce) {
  .mechanic-results {
    transition: none;
  }
}
</style>
