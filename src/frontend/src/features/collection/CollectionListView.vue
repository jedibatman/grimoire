<script setup lang="ts">
import { keepPreviousData, useQuery } from '@tanstack/vue-query'
import { computed, onBeforeUnmount, onMounted, ref, shallowRef, useTemplateRef, watch } from 'vue'
import { RouterLink, useRoute, useRouter, type LocationQuery } from 'vue-router'

import { deleteCollectionCard, type CollectionCardSummary } from '@/api'
import { normalizeCollectionQuery, normalizeSearch, type CollectionSort } from '@/shared/collectionUrlContext'
import { useFocusRecovery } from '@/shared/focusRecovery'
import { notify } from '@/shared/notices'
import { formatCount } from '@/shared/numbers'

import AnalyticsPanel from './AnalyticsPanel.vue'
import CollectionConfirmDialog from './CollectionConfirmDialog.vue'
import CollectionProblem from './CollectionProblem.vue'
import HighlightedText from './HighlightedText.vue'
import { findReturnedRow, rememberListVisit, takeListReturn } from './listReturn'
import {
  conditionLabel,
  conflictMessage,
  copyCount,
  deletedMessage,
  deleteQuestion,
  entryCount,
  finishLabel,
  printingLabel,
  sourceLabel,
  valueCaption,
  valueLabel,
} from './presentation'
import { emitProductEvent } from './productEvents'
import { collectionListQuery, useInvalidateCollection, useOwner } from './queries'
import { sameQuery } from './urlState'

const route = useRoute()
const router = useRouter()
const owner = useOwner()
const invalidate = useInvalidateCollection()

/** The longest search the list sends, in code points. */
const maxSearchCodePoints = 200
/** Typing waits this long after the last keystroke before it replaces the address. */
const searchDebounceMs = 300

const normalized = computed(() => normalizeCollectionQuery(route.query, 'list'))
const sort = computed(() => normalized.value.sort ?? 'name_identity')
/** The search in the address, trimmed; blank when there is none. */
const search = computed(() => normalized.value.q ?? '')
const searchTooLong = computed(() => [...search.value].length > maxSearchCodePoints)

// Keep the address canonical: only a non-blank trimmed `q` and `sort=value_desc` survive, without
// adding history.
watch(
  () => route.query,
  (query: LocationQuery) => {
    if (route.name === 'collection' && !sameQuery(query, normalized.value)) {
      void router.replace({ name: 'collection', query: normalized.value })
    }
  },
  { immediate: true },
)

// Entering the route, not a query change on it.
onMounted(() => {
  emitProductEvent({ eventName: 'value_surface_engaged', surface: 'collection_index', valueIntent: 'collection_overview' })
})

/** The list address for a search and an order; the search is kept first, as it is typed first. */
function listQuery(q: string, order: CollectionSort | 'name_identity') {
  const kept = normalizeSearch(q)
  return { ...(kept ? { q: kept } : {}), ...(order === 'value_desc' ? { sort: order } : {}) }
}

const searchField = useTemplateRef<HTMLInputElement>('search-field')
const draft = ref(search.value)
let searchTimer: ReturnType<typeof setTimeout> | undefined

function applySearch(q: string): void {
  clearTimeout(searchTimer)
  void router.replace({ name: 'collection', query: listQuery(q, sort.value) })
}

watch(search, (q) => {
  // Typing a trailing space must not be undone by the debounced replace landing.
  if (draft.value.trim() !== q) {
    draft.value = q
  }
})
watch(draft, (value) => {
  clearTimeout(searchTimer)
  const next = value.trim()
  if (next === search.value) {
    return
  }
  if (next === '') {
    applySearch('')
    return
  }
  searchTimer = setTimeout(() => applySearch(value), searchDebounceMs)
})

onBeforeUnmount(() => clearTimeout(searchTimer))

function clearSearch(): void {
  draft.value = ''
  // Focus moves before the panel holding Clear Search leaves, so it never drops to the page body.
  searchField.value?.focus()
  applySearch('')
}

const list = useQuery(() => ({
  ...collectionListQuery(owner.value, sort.value, searchTooLong.value ? '' : search.value),
  enabled: owner.value !== '' && !searchTooLong.value,
  placeholderData: keepPreviousData,
}))

const outcome = computed(() => list.data.value)
const problem = computed(() => (outcome.value && !outcome.value.ok ? outcome.value.problem : null))
const showProblem = computed(() => list.isError.value || problem.value !== null)
const result = computed(() => (outcome.value?.ok ? outcome.value.data : null))
const cards = computed(() => result.value?.data ?? [])
const loading = computed(() => !showProblem.value && result.value === null)
const refreshing = computed(() => list.isPlaceholderData.value && list.isFetching.value)
/** The whole collection is empty, by its stats, whatever the search. */
const collectionEmpty = computed(() => result.value !== null && result.value.meta.stats.unique_cards === 0)
/**
 * A searched list of a collection that has groups, none of which match. A previous answer kept
 * while the next loads is not one, so neither panel flashes during a search change.
 */
const noMatch = computed(
  () => search.value !== '' && cards.value.length === 0 && !collectionEmpty.value && !list.isPlaceholderData.value,
)
const showSearch = computed(() => !showProblem.value && !(collectionEmpty.value && search.value === ''))

const statusText = computed(() => {
  if (searchTooLong.value) {
    return `Search text can be at most ${String(maxSearchCodePoints)} characters.`
  }
  if (loading.value || refreshing.value) {
    return 'Loading collection…'
  }
  if (showProblem.value) {
    return list.isFetching.value ? 'Checking the collection again…' : 'The collection could not be shown.'
  }
  const groups = cards.value.length
  if (collectionEmpty.value) {
    return 'Your collection is empty.'
  }
  if (noMatch.value) {
    return `No entries match “${search.value}”.`
  }
  const order = sort.value === 'value_desc' ? 'highest value first' : 'by name'
  if (search.value !== '') {
    const total = result.value?.meta.stats.unique_cards ?? groups
    const verb = total === 1 ? 'matches' : 'match'
    return `${formatCount(groups)} of ${entryCount(total)} ${verb} “${search.value}”, ${order}.`
  }
  return `Showing ${entryCount(groups)}, ${order}.`
})

function setSort(next: 'name_identity' | 'value_desc'): void {
  if (next === 'value_desc') {
    emitProductEvent({
      eventName: 'value_surface_engaged',
      surface: 'collection_index',
      valueIntent: 'highest_value_sort',
      metadata: { sort: 'value_desc' },
    })
  }
  // The search goes with the order, including text typed but not yet written to the address.
  clearTimeout(searchTimer)
  void router.replace({ name: 'collection', query: listQuery(draft.value, next) })
}

function retry(): void {
  void list.refetch()
}

// Delete: the dialog names the group's copy count, and a confirmed delete moves focus to a named
// fallback because the Delete control that opened the dialog leaves with its row.
const deleteDialog = useTemplateRef<InstanceType<typeof CollectionConfirmDialog>>('delete-dialog')
const deleting = shallowRef<CollectionCardSummary | null>(null)
const deleteBusy = ref(false)
const deleteMessage = ref<string | null>(null)
/** The row whose link takes focus after a confirmed delete; `null` means the list heading. */
let focusFallback: string | null = null

function askDelete(card: CollectionCardSummary, event: MouseEvent): void {
  deleting.value = card
  deleteMessage.value = null
  deleteDialog.value?.open(event.currentTarget instanceof HTMLElement ? event.currentTarget : null)
}

async function confirmDelete(): Promise<void> {
  const card = deleting.value
  if (card === null || deleteBusy.value) {
    return
  }
  // 1. The fallback comes from the rows as they are now: the next row, else the previous one.
  const rows = cards.value
  const index = rows.findIndex((row) => row.id === card.id)
  focusFallback = rows[index + 1]?.id ?? rows[index - 1]?.id ?? null

  deleteBusy.value = true
  deleteMessage.value = null
  const deleted = await deleteCollectionCard(card.id)
  deleteBusy.value = false

  // A 404 means the group is already gone (deleted in another tab): the same as a delete.
  if (deleted.ok || deleted.problem.kind === 'not-found') {
    // 2. Close first, so focus is back on the Delete control inside the list.
    deleteDialog.value?.close()
    // 3. Then refetch; focus recovery sees the control leave and moves to the fallback.
    await invalidate()
    // 4. Show and speak the outcome.
    notify({ tone: 'success', text: deleted.ok ? deletedMessage(card) : `${card.name} was already deleted.` })
    return
  }
  deleteMessage.value =
    deleted.problem.kind === 'collection-conflict' ? conflictMessage : 'The card could not be deleted. Try again.'
  deleteDialog.value?.focusConfirm()
}

const listRegion = useTemplateRef<HTMLElement>('list-region')

function fallbackFocus(): HTMLElement | null {
  const row = focusFallback === null ? null : document.getElementById(rowLinkId(focusFallback))
  return row ?? listRegion.value?.querySelector<HTMLElement>('h2[tabindex="-1"]') ?? listRegion.value
}

useFocusRecovery(() => [result.value, showProblem.value], listRegion, fallbackFocus)

function rowLinkId(id: string): string {
  return `collection-card-${id}`
}

/** Remembers this list for the way back from the card page or form that a row's link opens. */
function rememberVisit(card: CollectionCardSummary, event: MouseEvent): void {
  // The router has taken the click by now, unless it opens another tab or window.
  if (event.defaultPrevented) {
    // A search still waiting would replace the address, and cancel the click while its page loads.
    clearTimeout(searchTimer)
    rememberListVisit(owner.value, listQuery(draft.value, sort.value), card)
  }
}

// Back from a card page or form: once the list is loaded and no refetch is running, focus goes to
// that card's link, once, unless the owner has moved on. Until then it is on the page heading,
// where the router puts it on every page change.
const heading = useTemplateRef<HTMLElement>('heading')
let returned = takeListReturn(owner.value, router.options.history.state['collectionReturn'])
let returnTimer: ReturnType<typeof setTimeout> | undefined
const settled = computed(() => result.value !== null && !showProblem.value && !list.isFetching.value)

function focusReturnedRow(): void {
  const row = returned === null ? null : findReturnedRow(cards.value, returned)
  returned = null
  const active = document.activeElement
  if (row === null || (active !== null && active !== document.body && active !== heading.value)) {
    return
  }
  const link = document.getElementById(rowLinkId(row.id))
  link?.focus({ preventScroll: true, focusVisible: true })
  link?.scrollIntoView({ block: 'center' })
}

watch(
  settled,
  (now) => {
    clearTimeout(returnTimer)
    if (now && returned !== null) {
      // After the router's own focus and scroll, which run in microtasks.
      returnTimer = setTimeout(focusReturnedRow)
    }
  },
  { immediate: true },
)
// Another search or order is no longer the list the owner came back to.
watch([search, sort], () => {
  returned = null
})
onBeforeUnmount(() => clearTimeout(returnTimer))

const addActions = [
  {
    key: 'single',
    title: 'Single-card add',
    lead: 'Find one card, then lock the print.',
    body: 'Search the MTG catalog for a specific card and continue into the full collection form.',
    to: { name: 'catalog', query: { acquisition_context: 'single_card' } },
    context: 'single_card',
  },
  {
    key: 'pack',
    title: 'Pack add',
    lead: 'Start from the opened set.',
    body: 'Narrow the same catalog flow by set, then confirm the exact print before saving copies.',
    to: { name: 'catalog', query: { acquisition_context: 'pack' } },
    context: 'pack',
  },
  {
    key: 'manual',
    title: 'Manual add',
    lead: 'Type the details yourself.',
    body: 'For other games, or a card the catalog does not have.',
    to: { name: 'collection-new', query: { game: 'other', acquisition_context: 'manual' } },
    context: 'manual',
  },
] as const

/** Every add tile records the context it starts. */
function chooseAddTile(context: 'single_card' | 'pack' | 'manual'): void {
  emitProductEvent({ eventName: 'collection_add_context_selected', surface: 'collection_index', acquisitionContext: context })
}
</script>

<template>
  <section
    class="collection-page"
    aria-labelledby="collection-title"
  >
    <header class="collection-header">
      <h1
        id="collection-title"
        ref="heading"
        tabindex="-1"
      >
        Collection
      </h1>
      <p class="lede">
        Every card you own, with its condition, notes, and value.
      </p>
    </header>

    <form
      v-if="showSearch"
      class="collection-search field"
      role="search"
      aria-label="Collection"
      @submit.prevent="applySearch(draft)"
    >
      <label for="collection-search">Search Your Collection</label>
      <input
        id="collection-search"
        ref="search-field"
        v-model="draft"
        type="search"
        name="q"
        :maxlength="maxSearchCodePoints"
        autocomplete="off"
        spellcheck="false"
        :aria-invalid="searchTooLong ? 'true' : undefined"
        :aria-describedby="searchTooLong ? 'collection-search-hint collection-status' : 'collection-search-hint'"
      >
      <p
        id="collection-search-hint"
        class="field-hint"
      >
        Matches card names, set codes, and notes.
      </p>
    </form>

    <p
      id="collection-status"
      class="collection-status"
      role="status"
      aria-live="polite"
    >
      {{ statusText }}
    </p>

    <!-- A search too long to send shows only the field and the status line. -->
    <CollectionProblem
      v-if="!searchTooLong && showProblem"
      :problem="list.isError.value ? null : problem"
      :retrying="list.isFetching.value"
      @retry="retry"
    />

    <template v-else-if="result && !searchTooLong">
      <section
        class="collection-stats"
        aria-label="Collection summary"
      >
        <article class="stat-tile">
          <h2 class="stat-label">
            Collection value
          </h2>
          <p class="stat-value">
            {{ result.meta.stats.total_value_usd_display ?? '—' }}
          </p>
          <p class="stat-caption">
            {{ valueCaption(result.meta.stats, result.meta.pricing) }}
          </p>
          <button
            type="button"
            class="button button-secondary"
            @click="setSort('value_desc')"
          >
            Review highest value
          </button>
        </article>
        <article class="stat-tile">
          <h2 class="stat-label">
            Total copies
          </h2>
          <p class="stat-value">
            {{ formatCount(result.meta.stats.total_copies) }}
          </p>
          <p class="stat-caption">
            Every copy you own.
          </p>
        </article>
        <article class="stat-tile">
          <h2 class="stat-label">
            Different cards
          </h2>
          <p class="stat-value">
            {{ formatCount(result.meta.stats.different_cards) }}
          </p>
          <p class="stat-caption">
            Each card counted once, whatever its printing, finish, or condition.
          </p>
        </article>
      </section>

      <AnalyticsPanel />

      <section
        class="add-actions"
        aria-label="Add cards"
      >
        <RouterLink
          v-for="action in addActions"
          :key="action.key"
          class="add-tile"
          :to="action.to"
          @click="chooseAddTile(action.context)"
        >
          <span class="add-title">{{ action.title }}</span>
          {{ ' ' }}
          <span class="add-lead">{{ action.lead }}</span>
          {{ ' ' }}
          <span class="add-body">{{ action.body }}</span>
        </RouterLink>
        <RouterLink
          class="add-tile"
          :to="{ name: 'collection-quick-add' }"
        >
          <span class="add-title">Quick Add</span>
          {{ ' ' }}
          <span class="add-lead">Type a name, press Enter.</span>
          {{ ' ' }}
          <span class="add-body">Add one copy at a time from the keyboard, with finish, condition, and set kept for the next card.</span>
        </RouterLink>
        <RouterLink
          class="add-tile"
          :to="{ name: 'collection-import-export' }"
        >
          <span class="add-title">Import And Export</span>
          {{ ' ' }}
          <span class="add-lead">Move cards in and out with files.</span>
          {{ ' ' }}
          <span class="add-body">Bring in a ManaBox CSV or a Grimoire backup, or download your collection as either.</span>
        </RouterLink>
      </section>

      <div
        ref="list-region"
        class="list-region"
        tabindex="-1"
      >
        <section
          v-if="noMatch"
          class="empty-panel"
          aria-labelledby="collection-no-match-title"
        >
          <h2
            id="collection-no-match-title"
            tabindex="-1"
          >
            No Matching Cards
          </h2>
          <button
            type="button"
            class="button button-secondary"
            @click="clearSearch"
          >
            Clear Search
          </button>
        </section>

        <section
          v-else-if="collectionEmpty"
          class="empty-panel"
          aria-labelledby="collection-empty-title"
        >
          <h2
            id="collection-empty-title"
            tabindex="-1"
          >
            No Cards Yet
          </h2>
          <p>
            Your collection is empty. Use Single-card add or Pack add to find a print in the MTG
            catalog, Import And Export to bring in a ManaBox export or a Grimoire backup, or Manual
            add for other games.
          </p>
        </section>

        <section
          v-else
          aria-labelledby="collection-list-title"
        >
          <div class="list-header">
            <h2
              id="collection-list-title"
              tabindex="-1"
            >
              Your Cards
            </h2>
            <!-- A native radio group: the checked radio is the current order. -->
            <fieldset class="segmented">
              <legend>Sort</legend>
              <label>
                <input
                  type="radio"
                  name="collection-sort"
                  value="name_identity"
                  :checked="sort === 'name_identity'"
                  @change="setSort('name_identity')"
                >
                <span>Name</span>
              </label>
              <label>
                <input
                  type="radio"
                  name="collection-sort"
                  value="value_desc"
                  :checked="sort === 'value_desc'"
                  @change="setSort('value_desc')"
                >
                <span>Highest value</span>
              </label>
            </fieldset>
          </div>

          <ul
            class="card-rows"
            :class="{ 'is-refreshing': refreshing }"
          >
            <li
              v-for="card in cards"
              :key="card.id"
              class="card-row"
            >
              <div class="card-row-main">
                <h3 class="card-row-name">
                  <RouterLink
                    :id="rowLinkId(card.id)"
                    :to="{ name: 'collection-card', params: { id: card.id } }"
                    @click="rememberVisit(card, $event)"
                  >
                    <HighlightedText
                      :text="card.name"
                      :query="search"
                    />
                  </RouterLink>
                </h3>
                <!-- Only the set code can match, so the collector number is never marked. -->
                <p
                  v-if="card.set_code"
                  class="card-row-printing"
                >
                  <HighlightedText
                    :text="card.set_code"
                    :query="search"
                  />{{ card.collector_number ? ` • ${card.collector_number}` : '' }}
                </p>
                <p
                  v-else
                  class="card-row-printing"
                >
                  {{ printingLabel(card) }}
                </p>
                <ul
                  class="chips"
                  aria-label="Details"
                >
                  <li>{{ copyCount(card.copy_count) }}</li>
                  <li>{{ finishLabel(card.finish) }}</li>
                  <li>{{ conditionLabel(card.condition) }}</li>
                  <li v-if="sourceLabel(card)">
                    {{ sourceLabel(card) }}
                  </li>
                </ul>
                <p
                  v-if="card.notes"
                  class="card-row-notes"
                >
                  <HighlightedText
                    :text="card.notes"
                    :query="search"
                  />
                </p>
              </div>
              <dl class="card-row-value">
                <dt>Estimated value</dt>
                <dd>{{ valueLabel(card) }}</dd>
              </dl>
              <div class="card-row-actions">
                <RouterLink
                  class="button button-secondary"
                  :to="{ name: 'collection-edit', params: { id: card.id } }"
                  :aria-label="`Edit ${card.name}`"
                  @click="rememberVisit(card, $event)"
                >
                  Edit
                </RouterLink>
                <button
                  type="button"
                  class="button button-secondary"
                  aria-haspopup="dialog"
                  :aria-label="`Delete ${card.name}`"
                  @click="askDelete(card, $event)"
                >
                  Delete
                </button>
              </div>
            </li>
          </ul>
        </section>
      </div>
    </template>

    <CollectionConfirmDialog
      ref="delete-dialog"
      :question="deleting ? deleteQuestion(deleting) : ''"
      detail="Every copy in this entry is removed. This cannot be undone."
      confirm-label="Confirm Delete"
      :message="deleteMessage"
      :busy="deleteBusy"
      @confirm="confirmDelete"
    />
  </section>
</template>

<style scoped>
.collection-search {
  max-width: 32rem;
}

.collection-status {
  margin: var(--space-lg) 0 0;
  color: var(--muted);
}

.collection-stats,
.add-actions {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 15rem), 1fr));
  gap: var(--space-lg);
  margin-top: var(--space-xxl);
}

.stat-tile,
.add-tile,
.card-row,
.empty-panel {
  min-width: 0;
  padding: var(--pad-panel);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.stat-label {
  margin: 0;
  color: var(--muted);
  font-family: inherit;
  font-size: var(--type-xs);
  font-weight: var(--weight-strong);
  letter-spacing: var(--tracking-eyebrow);
  text-transform: uppercase;
}

.stat-value {
  margin: var(--space-md) 0 0;
  color: var(--text-strong);
  font-size: var(--type-stat);
  font-weight: var(--weight-strong);
  overflow-wrap: anywhere;
}

.stat-caption {
  margin: var(--space-sm) 0 var(--space-lg);
  color: var(--muted);
  line-height: var(--leading-snug);
}

.add-tile {
  display: grid;
  gap: var(--space-xs);
  color: var(--text);
  text-decoration: none;
}

.add-tile:hover {
  border-color: var(--control-border);
}

.add-title {
  color: var(--link);
  font-size: var(--type-xs);
  font-weight: var(--weight-strong);
  letter-spacing: var(--tracking-eyebrow);
  text-transform: uppercase;
}

.add-lead {
  color: var(--text-strong);
  font-weight: var(--weight-strong);
}

.add-body {
  color: var(--muted);
  line-height: var(--leading-snug);
}

.list-region {
  margin-top: var(--space-xxl);
}

.list-region:focus-visible {
  outline-offset: var(--focus-offset-region);
}

.list-header {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  justify-content: space-between;
  gap: var(--space-lg);
}

.list-header h2 {
  margin: 0;
}

.segmented {
  display: inline-flex;
  flex-wrap: wrap;
  margin: 0;
  padding: var(--space-xxs);
  border: 1px solid var(--control-border);
  border-radius: var(--radius-md);
  gap: var(--space-xxs);
}

.segmented legend {
  float: left;
  align-self: center;
  margin-inline-end: var(--space-sm);
  padding-inline: var(--space-xs);
  color: var(--muted);
  font-weight: var(--weight-label);
}

.segmented label {
  display: inline-flex;
  min-height: 2.5rem;
  align-items: center;
  gap: var(--space-xs);
  padding: var(--space-xxs) var(--space-md);
  border-radius: var(--radius-sm);
  cursor: pointer;
}

.segmented label:has(input:checked) {
  color: var(--on-accent);
  background: var(--accent);
  font-weight: var(--weight-strong);
}

.segmented input {
  margin: 0;
  accent-color: var(--text-strong);
}

/* The checked option is filled with the accent, so the label draws the ring outside its edge. */
.segmented label:has(input:focus-visible) {
  outline: var(--focus-width) solid var(--focus);
  outline-offset: var(--focus-offset);
}

.segmented input:focus-visible {
  outline: none;
}

.card-rows {
  display: grid;
  gap: var(--space-lg);
  margin: var(--space-lg) 0 0;
  padding: 0;
  list-style: none;
  transition: opacity var(--duration-fast) var(--ease-standard);
}

.card-rows.is-refreshing {
  opacity: 0.45;
}

.card-row {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: var(--space-lg);
}

@media (width >= 48rem) {
  .card-row {
    grid-template-columns: minmax(0, 1fr) auto auto;
    align-items: center;
  }
}

.card-row-name {
  margin: 0;
  font-family: inherit;
  font-size: var(--type-md);
  overflow-wrap: anywhere;
}

.card-row-printing,
.card-row-notes {
  margin: var(--space-xs) 0 0;
  color: var(--muted);
  overflow-wrap: anywhere;
}

.chips {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-xs);
  margin: var(--space-sm) 0 0;
  padding: 0;
  list-style: none;
}

.chips li {
  padding: var(--space-hair) var(--space-sm);
  border: 1px solid var(--control-border);
  border-radius: var(--radius-pill);
  font-size: var(--type-sm);
}

.card-row-value {
  margin: 0;
}

.card-row-value dt {
  color: var(--muted);
  font-size: var(--type-xs);
  letter-spacing: var(--tracking-caps);
  text-transform: uppercase;
}

.card-row-value dd {
  margin: var(--space-xxs) 0 0;
  color: var(--text-strong);
  font-weight: var(--weight-strong);
}

.card-row-actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-sm);
}

.card-row-actions .button {
  display: inline-flex;
  align-items: center;
  text-decoration: none;
}

.empty-panel h2 {
  margin-top: 0;
}

@media (prefers-reduced-motion: reduce) {
  .card-rows {
    transition: none;
  }
}
</style>
