<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, shallowRef, useTemplateRef } from 'vue'

import {
  designateDeckCommander,
  putDeckEntry,
  searchCatalogCards,
  type ApiProblem,
  type CatalogOracleCardSummary,
  type DeckEntrySection,
} from '@/api'
import ManaSymbols from '@/shared/cards/ManaSymbols.vue'

import { entrySections, plural, sectionLabel } from './presentation'
import { useDeckWorkspace } from './queries'

const context = useDeckWorkspace()

const query = ref('')
const section = ref<DeckEntrySection>('mainboard')
// A number input's v-model can hold a number; the check reads it as text.
const quantity = ref<string | number>('1')

type SearchState =
  | { kind: 'idle' }
  | { kind: 'searching'; query: string }
  | { kind: 'results'; query: string; cards: readonly CatalogOracleCardSummary[] }
  | { kind: 'failed'; query: string; problem: ApiProblem | null }

const state = shallowRef<SearchState>({ kind: 'idle' })
const errors = shallowRef<Readonly<Record<string, readonly string[]>>>({})
const busy = ref(false)
let controller: AbortController | null = null

onBeforeUnmount(() => controller?.abort())

const isCommanderDeck = computed(() => context.workspace.value?.deck.format === 'commander')
/** The workspace already knows the catalog cannot be read, so a search would fail the same way. */
const catalogUnavailable = computed(
  () =>
    (context.workspace.value !== null && context.workspace.value.catalogState !== 'available') ||
    (state.value.kind === 'failed' && state.value.problem?.kind === 'unavailable'),
)

const statusText = computed(() => {
  const current = state.value
  switch (current.kind) {
    case 'idle':
      return 'Type a card name to search the catalog.'
    case 'searching':
      return 'Searching the catalog…'
    case 'results':
      return current.cards.length === 0
        ? `No cards matched “${current.query}”.`
        : `${plural(current.cards.length, 'card')} found. Choose one to add to ${sectionLabel(section.value)}.`
    case 'failed':
      return catalogUnavailable.value ? '' : 'The search could not be run. Try again.'
  }
  return ''
})

async function search(): Promise<void> {
  const text = query.value.trim()
  if (text === '') {
    state.value = { kind: 'idle' }
    return
  }
  controller?.abort()
  const current = new AbortController()
  controller = current
  state.value = { kind: 'searching', query: text }
  try {
    const outcome = await searchCatalogCards({ q: text }, { signal: current.signal })
    state.value = outcome.ok
      ? { kind: 'results', query: text, cards: outcome.data.data }
      : { kind: 'failed', query: text, problem: outcome.problem }
  } catch {
    // Aborted by a newer search or by leaving the page.
    return
  }
  if (catalogUnavailable.value) {
    // The form that held focus is replaced by the notice.
    await nextTick()
    unavailableNotice.value?.focus({ focusVisible: true })
  }
}

const unavailableNotice = useTemplateRef<HTMLElement>('unavailable-notice')
const checking = ref(false)

/** Clears a failed search and rereads the deck when it reported the catalog unreadable. */
async function checkAgain(): Promise<void> {
  if (checking.value) {
    return
  }
  checking.value = true
  state.value = { kind: 'idle' }
  if (context.workspace.value !== null && context.workspace.value.catalogState !== 'available') {
    await context.refetch()
  }
  checking.value = false
  await nextTick()
  // Back to the search when the catalog answers; otherwise the notice stays and keeps focus.
  ;(catalogUnavailable.value ? unavailableNotice.value : document.getElementById('deck-search-query'))?.focus({
    focusVisible: true,
  })
}

function fieldError(field: string): string | null {
  const messages = errors.value[field] ?? []
  return messages.length > 0 ? messages.join('; ') : null
}

/** A whole number of copies from 1 to the stored maximum, or `null`. */
function parsedQuantity(): number | null {
  const text = String(quantity.value).trim()
  if (!/^\d+$/u.test(text)) {
    return null
  }
  const value = Number(text)
  return value >= 1 && value <= 2_147_483_647 ? value : null
}

async function add(card: CatalogOracleCardSummary): Promise<void> {
  if (busy.value) {
    return
  }
  const copies = parsedQuantity()
  if (copies === null) {
    errors.value = { quantity: ['Enter a whole number of copies, at least 1.'] }
    document.getElementById('deck-search-quantity')?.focus()
    return
  }
  errors.value = {}
  // The PUT sets the quantity of the section's no-print entry for the card, so one already
  // there is replaced, not added to. An exact-print entry is a separate row.
  const replaces = (context.workspace.value?.entries ?? []).some(
    (entry) => entry.oracleCardId === card.id && entry.section === section.value && entry.catalogPrintId === null,
  )
  busy.value = true
  const outcome = await putDeckEntry(context.deckId.value, {
    section: section.value,
    oracleCardId: card.id,
    catalogPrintId: null,
    quantity: copies,
  })
  busy.value = false
  const problem = await context.settle(
    outcome,
    replaces
      ? `${card.name} in ${sectionLabel(section.value)} set to ${plural(copies, 'copy', 'copies')}.`
      : `Added ${plural(copies, 'copy', 'copies')} of ${card.name} to ${sectionLabel(section.value)}.`,
    `${card.name} could not be added. Try again.`,
  )
  if (problem?.kind === 'validation') {
    errors.value = problem.errors
  }
}

async function setCommander(card: CatalogOracleCardSummary): Promise<void> {
  if (busy.value) {
    return
  }
  errors.value = {}
  busy.value = true
  const outcome = await designateDeckCommander(context.deckId.value, { oracleCardId: card.id })
  busy.value = false
  const problem = await context.settle(outcome, `${card.name} is now a commander.`, `${card.name} could not be set as commander. Try again.`)
  if (problem?.kind === 'validation') {
    errors.value = problem.errors
  }
}

/** Errors on the card itself (the Oracle card or the command zone), shown above the results. */
const cardErrors = computed(() =>
  Object.entries(errors.value)
    .filter(([field]) => field !== 'quantity' && field !== 'section')
    .flatMap(([, messages]) => messages),
)
</script>

<template>
  <section
    class="deck-search"
    aria-labelledby="deck-search-title"
  >
    <h2 id="deck-search-title">
      Add Cards
    </h2>

    <div
      v-if="catalogUnavailable"
      ref="unavailable-notice"
      class="notice"
      tabindex="-1"
      data-testid="catalog-unavailable"
    >
      <p>
        <strong>Catalog unavailable.</strong>
        The card catalog cannot be read right now, so cards cannot be searched or added. The deck
        itself is unchanged.
      </p>
      <button
        type="button"
        class="button button-secondary"
        :aria-disabled="checking ? 'true' : undefined"
        @click="checkAgain"
      >
        Check Again
        <span
          v-if="checking"
          class="visually-hidden"
        >(checking)</span>
      </button>
    </div>

    <form
      v-else
      class="deck-search-form"
      role="search"
      aria-labelledby="deck-search-title"
      @submit.prevent="search"
    >
      <div class="field">
        <label for="deck-search-query">Card name</label>
        <input
          id="deck-search-query"
          v-model="query"
          type="search"
          autocomplete="off"
          maxlength="120"
        >
      </div>
      <div class="field">
        <label for="deck-search-section">Section</label>
        <select
          id="deck-search-section"
          v-model="section"
          :aria-invalid="fieldError('section') ? 'true' : undefined"
          :aria-describedby="fieldError('section') ? 'deck-search-section-error' : undefined"
        >
          <option
            v-for="option in entrySections"
            :key="option.value"
            :value="option.value"
          >
            {{ option.label }}
          </option>
        </select>
        <p
          v-if="fieldError('section')"
          id="deck-search-section-error"
          class="field-error"
        >
          {{ fieldError('section') }}
        </p>
      </div>
      <div class="field">
        <label for="deck-search-quantity">Quantity</label>
        <input
          id="deck-search-quantity"
          v-model="quantity"
          type="number"
          min="1"
          step="1"
          inputmode="numeric"
          :aria-invalid="fieldError('quantity') ? 'true' : undefined"
          :aria-describedby="fieldError('quantity') ? 'deck-search-quantity-error' : undefined"
        >
        <p
          v-if="fieldError('quantity')"
          id="deck-search-quantity-error"
          class="field-error"
        >
          {{ fieldError('quantity') }}
        </p>
      </div>
      <div class="deck-search-submit">
        <button
          type="submit"
          class="button"
        >
          Search
        </button>
      </div>
    </form>

    <p
      class="deck-search-status"
      role="status"
      aria-live="polite"
    >
      {{ catalogUnavailable ? '' : statusText }}
    </p>

    <p
      v-for="message in cardErrors"
      :key="message"
      class="field-error"
      role="alert"
    >
      {{ message }}
    </p>

    <ul
      v-if="!catalogUnavailable && state.kind === 'results' && state.cards.length > 0"
      class="search-results"
      aria-label="Search results"
    >
      <li
        v-for="card in state.cards"
        :key="card.id"
        class="search-result"
      >
        <div class="search-result-body">
          <p class="search-result-name">
            {{ card.name }}
            <ManaSymbols
              v-if="card.mana_symbols.length > 0"
              :tokens="card.mana_symbols"
              size="inline"
            />
          </p>
          <p
            v-if="card.type_line"
            class="field-hint"
          >
            {{ card.type_line }}
          </p>
        </div>
        <div class="search-result-actions">
          <button
            type="button"
            class="button button-secondary"
            :aria-label="`Add to ${sectionLabel(section)}: ${card.name}`"
            :aria-disabled="busy ? 'true' : undefined"
            @click="add(card)"
          >
            <!-- The name starts with this visible label, so it passes label-in-name. -->
            Add to {{ sectionLabel(section) }}
          </button>
          <button
            v-if="isCommanderDeck"
            type="button"
            class="button button-secondary"
            :aria-label="`Set as commander: ${card.name}`"
            :aria-disabled="busy ? 'true' : undefined"
            @click="setCommander(card)"
          >
            Set as commander
          </button>
        </div>
      </li>
    </ul>
  </section>
</template>

<style scoped>
.deck-search {
  margin-top: 2rem;
}

.deck-search-form {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 11rem), 1fr));
  align-items: end;
  gap: 0 1rem;
}

.deck-search-form .field:first-child {
  grid-column: 1 / -1;
}

.deck-search-form input[type="number"] {
  max-width: 100%;
  min-height: 2.75rem;
  padding: 0.6rem 0.8rem;
  border: 1px solid var(--control-border);
  border-radius: 0.45rem;
  color: var(--text-strong);
  background: var(--surface-sunken);
  font: inherit;
}

.deck-search-form [aria-invalid="true"] {
  border-color: var(--danger);
}

.deck-search-submit {
  margin-top: 1.5rem;
}

.deck-search-status {
  margin: 1rem 0 0;
  color: var(--muted);
}

.search-results {
  display: grid;
  gap: 0.5rem;
  margin: 0.75rem 0 0;
  padding: 0;
  list-style: none;
}

.search-result {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 0.75rem;
  padding: 0.6rem 0.75rem;
  border: 1px solid var(--border);
  border-radius: 0.55rem;
  background: var(--surface);
}

.search-result-body {
  min-width: 0;
}

.search-result-name {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.35rem;
  margin: 0;
  color: var(--text-strong);
  font-weight: 650;
  overflow-wrap: anywhere;
}

.search-result-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem;
}
</style>
