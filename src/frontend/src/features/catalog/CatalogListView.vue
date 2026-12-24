<script setup lang="ts">
import { keepPreviousData, useQuery } from '@tanstack/vue-query'
import { computed, inject, nextTick, onBeforeUnmount, ref, shallowRef, useTemplateRef, watch } from 'vue'
import { RouterLink, useRoute, useRouter, type RouteLocationRaw } from 'vue-router'

import ManaSymbols from '@/shared/cards/ManaSymbols.vue'
import { safeHttpsUrl } from '@/shared/cards/presentation'
import {
  catalogListBannerSlotKey,
  catalogListContextSlotKey,
  catalogResultExtrasSlotKey,
  catalogUrlContextKey,
} from '@/shared/catalogExtensions'
import { useFocusRecovery } from '@/shared/focusRecovery'
import { formatCount } from '@/shared/numbers'

import CatalogFiltersDialog from './CatalogFiltersDialog.vue'
import CatalogProblem from './CatalogProblem.vue'
import { colorLabel, formatLabel, resultImage, resultReleaseBadge, typeLabel } from './presentation'
import { catalogFilterOptionsQuery, catalogSearchQuery } from './queries'
import {
  activeFilterCount,
  catalogFilterKeys,
  defaultCatalogListState,
  isCanonicalCatalogQuery,
  maxSearchCodePoints,
  parseCatalogQuery,
  searchTextTooLong,
  toCatalogQuery,
  toggleFilterValue,
  withoutFilterValue,
  withoutFilters,
  type CatalogFilterKey,
  type CatalogListState,
} from './urlState'

/** Typing waits this long before it replaces the address. */
const searchDebounceMs = 650
/** A burst of filter toggles fetches once, after the last toggle settles. */
const filterDebounceMs = 300

const route = useRoute()
const router = useRouter()

// Extra URL state the app layer may provide; without it the catalog keeps only its own keys.
const urlContext = inject(catalogUrlContextKey, null) ?? undefined
// Controls another feature embeds above the results; nothing renders when none is provided.
const listBannerSlot = inject(catalogListBannerSlotKey, null)
const listContextSlot = inject(catalogListContextSlotKey, null)
// What other features add to each result with a display print, in order; nothing when none do.
const resultExtras = inject(catalogResultExtrasSlotKey, [])

/** The canonical query for a state, keeping the provided URL context. */
function queryFor(next: CatalogListState) {
  return toCatalogQuery(next, urlContext)
}

const state = computed(() => parseCatalogQuery(route.query, urlContext))
const tooLong = computed(() => searchTextTooLong(state.value.q))

// The state the results query reads. It follows the URL at once, except that filter toggles in
// the dialog wait until the burst settles.
const queryState = shallowRef<CatalogListState>(state.value)
// True from a filter toggle until its burst settles; address changes in a burst wait.
let filterBurst = false
// Set while a settled address change waits out the burst.
let filterTimer: ReturnType<typeof setTimeout> | undefined

function endFilterBurst(): void {
  clearTimeout(filterTimer)
  filterTimer = undefined
  filterBurst = false
  queryState.value = parseCatalogQuery(route.query, urlContext)
}

watch(state, (next) => {
  clearTimeout(filterTimer)
  filterTimer = undefined
  if (filterBurst) {
    filterTimer = setTimeout(endFilterBurst, filterDebounceMs)
    return
  }
  queryState.value = next
})

// The provided context can hold the search back (pack add before an opened set is chosen).
const withheld = computed(
  () => urlContext?.withholdResults(queryState.value.context ?? {}, queryState.value.sets) ?? false,
)

const { data, isError, isFetching, isPending, isPlaceholderData, refetch } = useQuery(() => ({
  ...catalogSearchQuery(queryState.value),
  enabled: !searchTextTooLong(queryState.value.q) && !withheld.value,
  placeholderData: keepPreviousData,
}))

const filtersOpen = ref(false)
const optionsNeeded = computed(() => filtersOpen.value || state.value.sets.length > 0)
const filterOptions = useQuery(() => ({ ...catalogFilterOptionsQuery(), enabled: optionsNeeded.value }))
const options = computed(() => (filterOptions.data.value?.ok ? filterOptions.data.value.data : null))
const optionsStatus = computed(() => {
  if (options.value) {
    return 'ready' as const
  }
  return filterOptions.isFetching.value || filterOptions.isPending.value ? ('loading' as const) : ('failed' as const)
})

// Keep the address canonical (defaults omitted, malformed page dropped, filters normalized)
// without adding history.
watch(
  () => route.query,
  (current) => {
    if (route.name === 'catalog' && !isCanonicalCatalogQuery(current, urlContext)) {
      void router.replace({ name: 'catalog', query: queryFor(state.value) })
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
  searchTimer = setTimeout(() => {
    void router.replace({ name: 'catalog', query: queryFor({ ...state.value, q: value, page: 1 }) })
  }, searchDebounceMs)
})

function search(): void {
  clearTimeout(searchTimer)
  void router.push({ name: 'catalog', query: queryFor({ ...state.value, q: draft.value, page: 1 }) })
}

onBeforeUnmount(() => {
  clearTimeout(searchTimer)
  clearTimeout(filterTimer)
})

const filtersButton = useTemplateRef<HTMLButtonElement>('filters-button')
const filtersDialog = useTemplateRef<InstanceType<typeof CatalogFiltersDialog>>('filters-dialog')

function openFilters(): void {
  filtersOpen.value = true
  filtersDialog.value?.open(filtersButton.value)
}

// Toggles can arrive faster than the address updates, so each builds on the last one sent.
let pendingFilterState: CatalogListState | null = null
function toggleFilter(key: CatalogFilterKey, value: string): void {
  const next = toggleFilterValue(pendingFilterState ?? state.value, key, value)
  pendingFilterState = next
  filterBurst = true
  const settled = (changedAddress: boolean) => {
    if (pendingFilterState !== next) {
      // A later toggle owns the burst now.
      return
    }
    pendingFilterState = null
    // The last toggle never reached the address (another navigation cancelled it, or the
    // address already matched), and no earlier change is waiting: end the burst now, or the
    // next unrelated address change would wait as if it were a toggle.
    if (!changedAddress && filterTimer === undefined) {
      endFilterBurst()
    }
  }
  void router.replace({ name: 'catalog', query: queryFor(next) }).then(
    (failure) => settled(failure === undefined),
    () => settled(false),
  )
}

const setNames = computed(() => new Map((options.value?.sets ?? []).map((set) => [set.code.toUpperCase(), set.name])))

function chipLabel(key: CatalogFilterKey, value: string): string {
  switch (key) {
    case 'sets':
      return setNames.value.get(value) ?? value
    case 'rarities':
      return formatLabel(value)
    case 'colors':
      return colorLabel(value)
    case 'types':
      return typeLabel(value)
    case 'keywords':
      return `Keyword: ${value}`
  }
}

const chips = computed(() =>
  catalogFilterKeys.flatMap((key) =>
    state.value[key].map((value) => ({
      key: `${key}:${value}`,
      label: chipLabel(key, value),
      to: { name: 'catalog', query: queryFor(withoutFilterValue(state.value, key, value)) } satisfies RouteLocationRaw,
    })),
  ),
)
const filterCount = computed(() => activeFilterCount(state.value))
const clearFiltersTo = computed<RouteLocationRaw>(() => ({ name: 'catalog', query: queryFor(withoutFilters(state.value)) }))

const outcome = computed(() => data.value)
// A search has no resource identity, so a bare 404 means the route is missing, not a card.
const problem = computed(() => {
  if (!outcome.value || outcome.value.ok) {
    return null
  }
  const found = outcome.value.problem
  return found.kind === 'not-found' ? { ...found, kind: 'unexpected' as const } : found
})
// A withheld search shows no results, not even the previous search's placeholder.
const result = computed(() => (!withheld.value && outcome.value?.ok ? outcome.value.data : null))
const showProblem = computed(() => !tooLong.value && !withheld.value && (isError.value || problem.value !== null))
const loading = computed(() => !tooLong.value && !withheld.value && isPending.value)
const refreshing = computed(() => isPlaceholderData.value && isFetching.value)

const statusText = computed(() => {
  if (tooLong.value) {
    return 'The search text is too long.'
  }
  if (withheld.value) {
    return 'Choose the opened set to see results.'
  }
  if (loading.value || refreshing.value) {
    return 'Loading catalog…'
  }
  if (showProblem.value) {
    return isFetching.value ? 'Checking the catalog again…' : 'The catalog could not be shown.'
  }
  const cards = result.value?.data.length ?? 0
  if (cards === 0) {
    return 'No cards found.'
  }
  const subject = state.value.q ? ` for “${state.value.q}”` : ''
  return `Showing ${cards} ${cards === 1 ? 'card' : 'cards'}${subject} on page ${state.value.page}.`
})

const resultsHeading = computed(() =>
  result.value?.meta.mode === 'search' && state.value.q ? `Results For “${state.value.q}”` : 'Browse Cards',
)
const matchCount = computed(() => {
  const total = result.value?.meta.total_entries ?? 0
  return `${formatCount(total)} ${total === 1 ? 'card' : 'cards'}`
})

const hasStartOver = computed(() => state.value.page > 1 || state.value.q !== '' || filterCount.value > 0)

function pageTo(page: number): RouteLocationRaw {
  return { name: 'catalog', query: queryFor({ ...state.value, page }) }
}

function detailTo(id: string): RouteLocationRaw {
  return { name: 'catalog-card', params: { id }, query: queryFor(state.value) }
}

/** A fresh search that keeps the provided URL context; with none, the bare list. */
const startOverTo = computed<RouteLocationRaw>(() => {
  const fresh: CatalogListState = { ...defaultCatalogListState, sets: [], rarities: [], colors: [], types: [], keywords: [] }
  if (state.value.context) {
    fresh.context = state.value.context
  }
  return { name: 'catalog', query: queryFor(fresh) }
})

// Paging replaces the list under the activated link, so move focus to the results heading. Only
// pagination does this; a search keeps focus in the search form. RouterLink's own click handler
// runs first and calls preventDefault only when it navigates in-app, so modifier clicks (new tab
// or window) never arm the focus move.
let focusResultsAfterPaging = false
const resultsHeadingElement = useTemplateRef<HTMLElement>('results-heading')
function pageLinkActivated(event: MouseEvent): void {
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
    // Script focus after a pointer click does not match :focus-visible by default; ask for the
    // indicator so the moved focus is always visible (WCAG 2.4.7).
    resultsHeadingElement.value?.focus({ focusVisible: true })
  },
)

const resultsRegion = useTemplateRef<HTMLElement>('results-region')

// Retry and Start Over replace the panel that holds them; keep focus in the results region
// instead of letting it fall to the page body.
useFocusRecovery(
  () => [loading.value, showProblem.value, result.value, tooLong.value, hasStartOver.value, withheld.value],
  resultsRegion,
  resultsRegion,
)

function retry(): void {
  void refetch()
}

/** The list-context slot's way to set one opened set; `null` clears the set filter. */
function selectOpenedSet(code: string | null): void {
  void router.replace({
    name: 'catalog',
    query: queryFor({ ...state.value, sets: code ? [code.toUpperCase()] : [], page: 1 }),
  })
}

const catalogNotReady = computed(() => problem.value?.kind === 'unavailable')
</script>

<template>
  <section
    class="catalog-page"
    aria-labelledby="catalog-title"
  >
    <header class="catalog-header">
      <h1
        id="catalog-title"
        class="catalog-title"
        tabindex="-1"
      >
        MTG Catalog
      </h1>
      <p class="lede">
        Find the card, then choose the print. Browse first, and search when you need to.
      </p>
    </header>

    <component
      :is="listBannerSlot"
      v-if="listBannerSlot"
    />
    <component
      :is="listContextSlot"
      v-if="listContextSlot"
      :opened-sets="state.sets"
      :select-opened-set="selectOpenedSet"
      :catalog-not-ready="catalogNotReady"
    />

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
          :maxlength="maxSearchCodePoints"
          autocomplete="off"
          spellcheck="false"
          placeholder="Leave blank to browse, or use * for everything"
          :aria-invalid="tooLong ? 'true' : undefined"
          :aria-describedby="tooLong ? 'catalog-search-hint catalog-search-error' : 'catalog-search-hint'"
        >
        <button
          type="submit"
          class="button"
        >
          Search
        </button>
        <button
          ref="filters-button"
          type="button"
          class="button button-secondary"
          aria-haspopup="dialog"
          :aria-label="filterCount > 0 ? `Filters, ${filterCount} active` : undefined"
          @click="openFilters"
        >
          <!-- The space keeps the count a separate visible word inside the button's name. -->
          Filters{{ ' ' }}<span
            v-if="filterCount > 0"
            class="filter-count"
            aria-hidden="true"
          >{{ filterCount }}</span>
        </button>
      </div>
      <p
        id="catalog-search-hint"
        class="field-hint"
      >
        Searches card and face names, up to 200 characters.
      </p>
    </form>

    <div
      v-if="chips.length > 0"
      class="filter-chips"
      role="group"
      aria-label="Active filters"
    >
      <RouterLink
        v-for="chip in chips"
        :key="chip.key"
        class="filter-chip"
        :to="chip.to"
        replace
        :aria-label="`Remove filter: ${chip.label}`"
      >
        <span>{{ chip.label }}</span>
        <span aria-hidden="true">×</span>
      </RouterLink>
      <RouterLink
        class="filter-chip filter-chip-clear"
        :to="clearFiltersTo"
        replace
      >
        Clear filters
      </RouterLink>
    </div>

    <CatalogFiltersDialog
      ref="filters-dialog"
      :state="state"
      :options="options"
      :options-status="optionsStatus"
      @toggle="toggleFilter"
      @retry-options="filterOptions.refetch()"
    />

    <div
      ref="results-region"
      class="results-region"
      role="region"
      aria-label="Catalog results"
      tabindex="-1"
      :aria-busy="refreshing ? 'true' : 'false'"
    >
      <p
        id="catalog-status"
        class="catalog-status"
        role="status"
        aria-live="polite"
      >
        {{ statusText }}
      </p>

      <section
        v-if="tooLong"
        class="problem-panel"
        aria-labelledby="catalog-too-long-title"
      >
        <h2 id="catalog-too-long-title">
          Search Text Too Long
        </h2>
        <!-- Describes the search field while it shows, and the field is marked invalid. -->
        <p id="catalog-search-error">
          Search text can be at most 200 characters. Shorten the search and try again.
        </p>
        <RouterLink
          class="text-link"
          :to="startOverTo"
        >
          Start Over
        </RouterLink>
      </section>

      <CatalogProblem
        v-else-if="!loading && showProblem"
        :problem="isError ? null : problem"
        :retrying="isFetching"
        @retry="retry"
      />

      <section
        v-else-if="result && result.data.length === 0"
        class="empty-panel"
        aria-labelledby="catalog-empty-title"
      >
        <h2 id="catalog-empty-title">
          No Cards Found
        </h2>
        <p v-if="state.page > 1">
          This page is past the end of the results.
        </p>
        <p v-else-if="state.q || filterCount > 0">
          No cards matched that search. Adjust the text or filters.
        </p>
        <p v-else>
          No cards are available in the local catalog yet.
        </p>
        <RouterLink
          v-if="hasStartOver"
          class="text-link"
          :to="startOverTo"
        >
          Start Over
        </RouterLink>
      </section>

      <section
        v-else-if="result"
        aria-labelledby="catalog-results-title"
      >
        <div class="results-header">
          <h2
            id="catalog-results-title"
            ref="results-heading"
            class="results-title"
            tabindex="-1"
          >
            {{ resultsHeading }}
          </h2>
          <p class="results-context">
            {{ matchCount }} · Page {{ state.page }} of {{ Math.max(result.meta.total_pages, 1) }}
          </p>
        </div>

        <ol
          class="card-results"
          :class="{ 'is-refreshing': refreshing }"
        >
          <li
            v-for="card in result.data"
            :key="card.id"
            class="card-result"
          >
            <div class="result-art">
              <img
                v-if="safeHttpsUrl(resultImage(card))"
                :src="safeHttpsUrl(resultImage(card)) ?? undefined"
                alt=""
                width="488"
                height="680"
                loading="lazy"
                referrerpolicy="no-referrer"
              >
              <p
                v-else
                class="no-image"
              >
                No image
              </p>
              <p
                v-if="resultReleaseBadge(card) || card.face_count > 1"
                class="result-badges"
              >
                <span
                  v-if="resultReleaseBadge(card)"
                  class="badge badge-pending"
                >{{ resultReleaseBadge(card) }}</span>
                <span
                  v-if="card.face_count > 1"
                  class="badge"
                >{{ card.face_count }} faces</span>
              </p>
            </div>
            <h3 class="result-name">
              <RouterLink
                class="card-link"
                :to="detailTo(card.id)"
              >
                {{ card.name }}
              </RouterLink>
            </h3>
            <dl class="result-stats">
              <div>
                <dt>Colors</dt>
                <dd>
                  <ManaSymbols
                    v-if="card.color_identity_symbols.length > 0"
                    :tokens="card.color_identity_symbols"
                  />
                  <template v-else>
                    Colorless
                  </template>
                </dd>
              </div>
              <div>
                <dt>Prints</dt>
                <dd>{{ card.print_count }} total · {{ card.standard_family_print_count }} std</dd>
              </div>
            </dl>
            <div
              v-if="resultExtras.length > 0 && card.display_print_id"
              class="result-extras"
            >
              <component
                :is="extra"
                v-for="(extra, index) in resultExtras"
                :key="index"
                :oracle-card-id="card.id"
                :name="card.name"
                :display-print-id="card.display_print_id"
              />
            </div>
          </li>
        </ol>

        <nav
          class="pagination"
          aria-label="Catalog pages"
        >
          <RouterLink
            v-if="state.page > 1"
            :to="pageTo(state.page - 1)"
            rel="prev"
            @click="pageLinkActivated"
          >
            Previous Page
          </RouterLink>
          <span aria-current="page">Page {{ state.page }}</span>
          <RouterLink
            v-if="result.meta.has_more"
            :to="pageTo(state.page + 1)"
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
  gap: var(--space-sm);
  margin-top: var(--space-section);
}

.search-form label {
  font-weight: var(--weight-label);
}

.search-row {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-md);
}

.search-row input {
  flex: 1 1 14rem;
  min-width: 0;
}

.filter-count {
  display: inline-grid;
  min-width: 1.4rem;
  height: 1.4rem;
  margin-inline-start: var(--space-xxs);
  padding-inline: var(--space-xxs);
  place-items: center;
  border-radius: var(--radius-pill);
  color: var(--on-accent);
  background: var(--accent);
  font-size: var(--type-xs);
}

.filter-chips {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-sm);
  margin-top: var(--space-lg);
}

.filter-chip {
  display: inline-flex;
  align-items: center;
  gap: var(--space-sm);
  min-height: var(--control-height);
  padding: var(--space-xs) var(--space-md);
  border: 1px solid var(--control-border);
  border-radius: var(--radius-sm);
  color: var(--text);
  background: var(--surface);
  text-decoration: none;
  overflow-wrap: anywhere;
}

.filter-chip-clear {
  color: var(--link);
  font-weight: var(--weight-strong);
  text-decoration: underline;
}

.results-region {
  margin-top: var(--space-xxl);
}

.results-region:focus-visible {
  outline-offset: var(--focus-offset-region);
}

.results-header {
  margin: var(--space-xxl) 0 var(--space-lg);
}

.results-title {
  overflow-wrap: anywhere;
}

.results-context {
  margin: var(--space-xs) 0 0;
  color: var(--muted);
}

.card-results {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(min(100%, 13rem), 1fr));
  gap: var(--space-lg);
  margin: 0;
  padding: 0;
  list-style: none;
  transition: opacity var(--duration-fast) var(--ease-standard);
}

.card-results.is-refreshing {
  opacity: 0.45;
}

.card-result {
  position: relative;
  display: grid;
  min-width: 0;
  align-content: start;
  gap: var(--space-sm);
  padding: var(--space-md);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--surface);
}

.card-result:hover {
  border-color: var(--control-border);
}

.result-art {
  position: relative;
}

.result-art img {
  display: block;
  width: 100%;
  height: auto;
  border-radius: var(--radius-sm);
}

.no-image {
  display: grid;
  margin: 0;
  aspect-ratio: 488 / 680;
  place-items: center;
  border: 1px dashed var(--control-border);
  border-radius: var(--radius-sm);
  color: var(--muted);
}

.result-badges {
  position: absolute;
  top: 0.5rem;
  left: 0.5rem;
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-xs);
  margin: 0;
}

.badge {
  padding: var(--space-hair) var(--space-sm);
  border: 1px solid var(--control-border);
  border-radius: var(--radius-xs);
  color: var(--text-strong);
  background: var(--surface-raised);
  font-size: var(--type-xs);
  font-weight: var(--weight-strong);
  letter-spacing: var(--tracking-caps);
  text-transform: uppercase;
}

.badge-pending {
  border-color: var(--warning);
}

.result-name {
  margin: 0;
  font-family: inherit;
  font-size: var(--type-base);
  font-weight: var(--weight-strong);
  overflow-wrap: anywhere;
}

/* The whole card opens the detail, while the link's name stays the card name. */
.card-link::after {
  position: absolute;
  inset: 0;
  content: "";
}

.result-stats {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: var(--space-sm);
  margin: 0;
}

.result-stats dt {
  color: var(--muted);
  font-size: var(--type-xs);
  letter-spacing: var(--tracking-caps);
  text-transform: uppercase;
}

.result-stats dd {
  margin: var(--space-xxs) 0 0;
  font-size: var(--type-sm);
}

/* Above the card link's overlay, so an extra takes its own clicks, while a click on the strip
   between extras still reaches the card link. */
.result-extras {
  position: relative;
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-sm);
  pointer-events: none;
}

.result-extras > * {
  pointer-events: auto;
}

/* Extras that render nothing leave only comment nodes, which `:empty` ignores: no gap remains. */
.result-extras:empty {
  display: none;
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

.pagination {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-lg);
  margin-top: var(--space-xxl);
}

.pagination a {
  display: inline-flex;
  min-height: var(--control-height);
  align-items: center;
}

.pagination [aria-current="page"] {
  color: var(--muted);
}

@media (prefers-reduced-motion: reduce) {
  .card-results {
    transition: none;
  }
}
</style>
