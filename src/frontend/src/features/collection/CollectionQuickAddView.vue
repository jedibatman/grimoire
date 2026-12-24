<script setup lang="ts">
import { useQueries, useQuery, useQueryClient } from '@tanstack/vue-query'
import { computed, nextTick, onBeforeUnmount, ref, useTemplateRef, watch } from 'vue'
import { RouterLink, useRoute, useRouter, type LocationQuery, type RouteLocationRaw } from 'vue-router'

import {
  listCatalogCardPrints,
  searchCatalogCards,
  type CatalogPrint,
  type CollectionCondition,
  type CollectionOwnedCountEntry,
} from '@/api'
import { announce } from '@/shared/announcer'
import {
  normalizeCollectionQuery,
  type QuickAddCondition,
  type QuickAddFinish,
} from '@/shared/collectionUrlContext'
import { formatCount } from '@/shared/numbers'
import { useOwner } from '@/shared/ownerQueries'

import { useAddOne, type AddedEntry, type AddOneSettings } from './addOne'
import { summaryFromCatalogPrint, type PrintSummary } from './formState'
import { ownedCountsQuery } from './ownedCounts'
import { conditionLabel, conditions, copyCount, finishLabel } from './presentation'
import { catalogSetOptionsQuery } from './queries'
import { sameQuery } from './urlState'

/**
 * Quick Add: a "Card Name" combobox over the catalog search that adds one copy of the active
 * option's print per Enter, with Finish, Condition, and Set settings kept in the URL and an
 * "Added This Visit" log with Undo per row. A successful add is announced and logged, never a
 * notice; a failure shows in the page's status line.
 */

/** The type-ahead searches from this many code points. */
const minSearchCodePoints = 2
/** How long the type-ahead waits after the last keystroke. */
const searchDebounceMs = 250
/** The most cards the listbox offers. */
const maxOptions = 8

const route = useRoute()
const router = useRouter()
const owner = useOwner()
const queryClient = useQueryClient()
const { addOneCopy, undoAdd } = useAddOne()
const nameField = useTemplateRef<HTMLInputElement>('name-field')

// --- Settings, kept in the URL ---------------------------------------------------------------

const settings = computed(() => normalizeCollectionQuery(route.query, 'quick-add'))
const condition = computed<CollectionCondition>(() => settings.value.condition ?? 'near_mint')

/** The three settings; an absent one is its default. */
interface Settings {
  finish?: QuickAddFinish | undefined
  condition?: QuickAddCondition | undefined
  set?: string | undefined
}

/** The settings as a query, in the order the address shows them, without the defaults. */
function settingsQuery(values: Settings): Record<string, string> {
  const query: Record<string, string> = {}
  if (values.finish) {
    query['finish'] = values.finish
  }
  if (values.condition) {
    query['condition'] = values.condition
  }
  if (values.set) {
    query['set'] = values.set
  }
  return query
}

function writeSettings(values: Settings): void {
  void router.replace({ name: 'collection-quick-add', query: settingsQuery(values) })
}

// Keep the address canonical, without adding history.
watch(
  () => route.query,
  (query: LocationQuery) => {
    if (route.name === 'collection-quick-add' && !sameQuery(query, settingsQuery(settings.value))) {
      writeSettings(settings.value)
    }
  },
  { immediate: true },
)

const setOptionsRead = useQuery(() => catalogSetOptionsQuery())
/** The catalog's sets, upper-cased, or `null` until they load. */
const setOptions = computed(() =>
  setOptionsRead.data.value?.ok
    ? setOptionsRead.data.value.data.sets.map((set) => ({ code: set.code.toUpperCase(), name: set.name }))
    : null,
)

// A set the catalog does not hold is dropped once the options load.
watch(
  [setOptions, () => settings.value.set],
  ([known, set]) => {
    if (route.name === 'collection-quick-add' && known !== null && set !== undefined && !known.some((option) => option.code === set)) {
      writeSettings({ ...settings.value, set: undefined })
    }
  },
  { immediate: true },
)

function chooseFinish(finish: 'default' | 'foil'): void {
  writeSettings({ ...settings.value, finish: finish === 'foil' ? 'foil' : undefined })
}

function chooseCondition(event: Event): void {
  const value = event.target instanceof HTMLSelectElement ? event.target.value : ''
  const kept = normalizeCollectionQuery({ condition: value }, 'quick-add').condition
  writeSettings({ ...settings.value, condition: kept })
}

function chooseSet(event: Event): void {
  const value = event.target instanceof HTMLSelectElement ? event.target.value : ''
  writeSettings({ ...settings.value, set: value === '' ? undefined : value })
}

// --- The type-ahead --------------------------------------------------------------------------

/** One card the search offered, with its display print. */
interface CardOption {
  oracleCardId: string
  name: string
  printCount: number
  print: PrintSummary
}

/** One row of the listbox: a card, or one of the active card's prints. */
interface Option {
  id: string
  print: PrintSummary
  /** The card, for a card row: its name, print count, and owned count. */
  card: CardOption | null
}

/** A finished search for one text and set. `options` is `null` when the search failed. */
interface Results {
  key: string
  options: CardOption[] | null
}

const text = ref('')
const results = ref<Results | null>(null)
/** The active card's prints, while Other Prints lists them. */
const printsOf = ref<{ card: CardOption; cardIndex: number; prints: PrintSummary[] } | null>(null)
const active = ref(-1)
/** The latest failure, in the status line. */
const status = ref('')
let searchTimer: ReturnType<typeof setTimeout> | undefined
const searches = new Map<string, Promise<CardOption[] | null>>()

/** The search for the current text and set, or `null` under two code points. */
const searchKey = computed(() => {
  const q = text.value.trim()
  return [...q].length < minSearchCodePoints ? null : JSON.stringify([settings.value.set ?? '', q])
})

function toCardOption(result: { id: string; name: string; print_count: number; display_print: CatalogPrint | null }): CardOption | null {
  return result.display_print === null
    ? null
    : { oracleCardId: result.id, name: result.name, printCount: result.print_count, print: summaryFromCatalogPrint(result.display_print) }
}

/** Searches once per text and set; a failed search is tried again next time. */
function search(key: string): Promise<CardOption[] | null> {
  let pending = searches.get(key)
  if (pending === undefined) {
    const [set, q] = JSON.parse(key) as [string, string]
    pending = searchCatalogCards({ q, sets: set === '' ? [] : [set] }).then((outcome) =>
      outcome.ok
        ? outcome.data.data
            .map(toCardOption)
            .filter((option): option is CardOption => option !== null)
            .slice(0, maxOptions)
        : null,
    )
    searches.set(key, pending)
    void pending.then((options) => {
      if (options === null) {
        searches.delete(key)
      }
    })
  }
  return pending
}

/**
 * Loads the results for `key`; when it is still the current search, its first option becomes
 * active. A failed search is replaced by the next one's answer.
 */
async function load(key: string): Promise<void> {
  const options = await search(key)
  if (key === searchKey.value && (results.value?.key !== key || results.value.options === null)) {
    results.value = { key, options }
    printsOf.value = null
    active.value = options !== null && options.length > 0 ? 0 : -1
  }
}

// A new text drops the earlier options at once, so nothing from earlier text is ever active.
watch(searchKey, (key) => {
  clearTimeout(searchTimer)
  results.value = null
  printsOf.value = null
  active.value = -1
  if (key !== null) {
    searchTimer = setTimeout(() => void load(key), searchDebounceMs)
  }
})

onBeforeUnmount(() => clearTimeout(searchTimer))

const cardOptions = computed(() => (results.value !== null && results.value.key === searchKey.value ? (results.value.options ?? []) : []))

const options = computed<Option[]>(() =>
  printsOf.value !== null
    ? printsOf.value.prints.map((print) => ({ id: `quick-add-print-${print.id}`, print, card: null }))
    : cardOptions.value.map((card) => ({ id: `quick-add-card-${card.oracleCardId}`, print: card.print, card })),
)

const activeOption = computed(() => options.value[active.value] ?? null)
const expanded = computed(() => options.value.length > 0)
const noMatch = computed(() => printsOf.value === null && results.value?.key === searchKey.value && results.value.options?.length === 0)
const searchFailed = computed(() => results.value !== null && results.value.key === searchKey.value && results.value.options === null)

// The owner's copies of each offered card, from the batched owned-counts loader.
const ownedReads = useQueries({
  queries: computed(() =>
    cardOptions.value.map((card) => ({ ...ownedCountsQuery(owner.value, card.oracleCardId), enabled: owner.value !== '' })),
  ),
})

/** "Owned: {n}", "Not Owned", or nothing while the count is unknown. */
function ownedText(card: CardOption): string {
  const index = cardOptions.value.indexOf(card)
  const outcome = ownedReads.value[index]?.data as { ok: true; data: CollectionOwnedCountEntry } | { ok: false } | undefined
  if (owner.value === '' || outcome?.ok !== true) {
    return ''
  }
  return outcome.data.copies > 0 ? `Owned: ${formatCount(outcome.data.copies)}` : 'Not Owned'
}

/** "{SET} #{number}", as every Quick Add string names a print. */
function printLabel(print: PrintSummary): string {
  return `${print.setCode.toUpperCase()} #${print.collectorNumber}`
}

function move(step: number): void {
  const count = options.value.length
  if (count > 0) {
    active.value = active.value < 0 ? (step > 0 ? 0 : count - 1) : (active.value + step + count) % count
  }
}

/** Lists the active card's prints, limited to the Set setting, in the same listbox. */
async function openPrints(): Promise<void> {
  const option = activeOption.value
  const card = option?.card ?? null
  if (card === null) {
    return
  }
  const cardIndex = active.value
  const key = searchKey.value
  const outcome = await queryClient.fetchQuery({
    queryKey: ['collection', 'catalog-prints', card.oracleCardId] as const,
    queryFn: ({ signal }: { signal: AbortSignal }) => listCatalogCardPrints(card.oracleCardId, { signal }),
    staleTime: 5 * 60_000,
  })
  if (!outcome.ok || key !== searchKey.value || activeOption.value?.card !== card) {
    return
  }
  const set = settings.value.set
  const prints = [
    ...outcome.data.print_families.flatMap((family) => [family.base_print, ...family.variations]),
    ...outcome.data.special_prints,
  ]
    .map(summaryFromCatalogPrint)
    .filter((print) => set === undefined || print.setCode.toUpperCase() === set)
  if (prints.length > 0) {
    printsOf.value = { card, cardIndex, prints }
    active.value = Math.max(0, prints.findIndex((print) => print.id === card.print.id))
  }
}

function closePrints(): void {
  const shown = printsOf.value
  if (shown !== null) {
    printsOf.value = null
    active.value = shown.cardIndex
  }
}

async function focusField(select = false): Promise<void> {
  await nextTick()
  nameField.value?.focus()
  if (select) {
    nameField.value?.select()
  }
}

/** The catalog's add-print dialog for `print`, with the single-card context. */
function fullForm(print: PrintSummary): RouteLocationRaw {
  return {
    name: 'catalog-card',
    params: { id: print.oracleCardId },
    query: { add_print: 'true', catalog_print_id: print.id, acquisition_context: 'single_card' },
  }
}

function openFullForm(): void {
  const option = activeOption.value
  if (option !== null) {
    void router.push(fullForm(option.print))
  }
}

/** What an Enter adds: the active option's print, or the first option of a search still to answer. */
type PressedAdd = { kind: 'print'; print: PrintSummary } | { kind: 'search'; key: string; loaded: Promise<void> }

/** Every add runs after the one pressed before it. */
let addQueue: Promise<void> = Promise.resolve()

/**
 * What an Enter adds, taken when it is pressed: the active option's print; or, while the
 * current text's search is pending, still in its debounce, or failed, that search, started now
 * (a failed one with a new request). With no option for the current text, nothing.
 */
function pressedAdd(): PressedAdd | null {
  const option = activeOption.value
  if (option !== null) {
    return { kind: 'print', print: option.print }
  }
  const key = searchKey.value
  if (key === null || printsOf.value !== null || (results.value?.key === key && results.value.options !== null)) {
    return null
  }
  clearTimeout(searchTimer)
  return { kind: 'search', key, loaded: load(key) }
}

/**
 * Queues one add for the Enter or Add One just pressed, after every add pressed before it, with
 * the finish and condition set at the press. A pressed search waits for its results and adds
 * their first option only if its text is still the current one, so an add is never made from
 * earlier text.
 */
function add(): Promise<void> {
  const pressed = pressedAdd()
  if (pressed === null) {
    return addQueue
  }
  const pressedText = text.value
  const pressedSettings: AddOneSettings = { finish: settings.value.finish ?? null, condition: condition.value }
  const queued = addQueue.then(async () => {
    let print: PrintSummary
    if (pressed.kind === 'search') {
      await pressed.loaded
      const first = pressed.key === searchKey.value && results.value?.key === pressed.key ? results.value.options?.[0] : undefined
      if (first === undefined) {
        return
      }
      print = first.print
    } else {
      print = pressed.print
    }
    await save(print, pressedText, pressedSettings)
  })
  // A defect in one add surfaces to its caller and never blocks the adds pressed after it.
  addQueue = queued.catch(() => undefined)
  return queued
}

/** Saves one copy of `print` as `pressedSettings`; on success selects the field's text only if it still reads `pressedText`. */
async function save(print: PrintSummary, pressedText: string, pressedSettings: AddOneSettings): Promise<void> {
  status.value = ''
  const subject = `${print.name} (${printLabel(print)})`
  const outcome = await addOneCopy(print, pressedSettings, 'quick_add')
  switch (outcome.kind) {
    case 'added': {
      log.value.unshift({ id: nextRow++, entry: outcome.entry, state: 'added', undoing: false })
      void announce(`Added ${subject}. Now ${formatCount(outcome.entry.printCopyCount ?? 1)} owned.`)
      await focusField(text.value === pressedText)
      return
    }
    case 'foil-refused':
      status.value = `${printLabel(print)} has no foil finish. Choose another print, or set Finish to Print Default.`
      return
    case 'conflict':
      status.value = `${subject} was not added because the collection changed at the same time. Try again.`
      return
    case 'unavailable':
      status.value = `${subject} was not added because the collection is unavailable.`
      return
    default:
      status.value = `${subject} was not added. Try again, or use Full Form.`
  }
}

function onKeydown(event: KeyboardEvent): void {
  switch (event.key) {
    case 'ArrowDown':
      event.preventDefault()
      move(1)
      return
    case 'ArrowUp':
      event.preventDefault()
      move(-1)
      return
    case 'ArrowRight': {
      const input = event.target as HTMLInputElement
      if (printsOf.value === null && activeOption.value?.card && input.selectionEnd === input.value.length) {
        event.preventDefault()
        void openPrints()
      }
      return
    }
    case 'Escape':
      if (printsOf.value !== null) {
        event.preventDefault()
        closePrints()
      }
      return
    case 'Enter':
      event.preventDefault()
      // A held Enter repeats; only the press itself adds.
      if (event.repeat) {
        return
      }
      if (event.shiftKey) {
        openFullForm()
      } else {
        void add()
      }
      return
  }
}

async function pressOtherPrints(): Promise<void> {
  await openPrints()
  await focusField()
}

async function pressAdd(): Promise<void> {
  const added = add()
  // Focus goes back to the field at once; the add selects its text when it saves.
  await focusField()
  await added
}

/** A pointer press on an option makes it active and leaves focus in the field. */
function choose(index: number): void {
  active.value = index
  void focusField()
}

// --- The log ---------------------------------------------------------------------------------

interface LogRow {
  id: number
  entry: AddedEntry
  state: 'added' | 'removed' | 'changed' | 'missing'
  undoing: boolean
}

const log = ref<LogRow[]>([])
let nextRow = 0

/** The copies this visit added that are still in the collection. */
const copiesAdded = computed(() => log.value.filter((row) => row.state === 'added' || row.state === 'changed').length)

const rowResults: Readonly<Record<Exclude<LogRow['state'], 'added'>, string>> = {
  removed: 'Removed',
  changed: 'Kept: changed since it was added',
  missing: 'Already removed',
}

async function undo(row: LogRow): Promise<void> {
  if (row.undoing) {
    return
  }
  row.undoing = true
  // Cleared now, so a repeated failure is said again when it returns.
  status.value = ''
  const subject = `${row.entry.print.name} (${printLabel(row.entry.print)})`
  const outcome = await undoAdd(row.entry)
  row.undoing = false
  switch (outcome.kind) {
    case 'removed':
      row.state = 'removed'
      void announce(`Removed the copy of ${subject}.`)
      break
    case 'changed':
      row.state = 'changed'
      void announce(`The copy of ${subject} was changed after it was added, so it was kept.`)
      break
    case 'missing':
      row.state = 'missing'
      void announce(`The copy of ${subject} is no longer in your collection.`)
      break
    default:
      // The row keeps its Undo, and focus stays on it; the status line says why.
      status.value = `The copy of ${subject} could not be removed. Remove it from the collection page.`
      return
  }
  // The row's Undo is gone, so focus goes back to the Card Name field.
  await focusField()
}
</script>

<template>
  <section
    class="quick-add-page"
    aria-labelledby="quick-add-title"
  >
    <header>
      <h1
        id="quick-add-title"
        tabindex="-1"
      >
        Quick Add
      </h1>
    </header>

    <fieldset class="quick-add-settings">
      <legend>Settings</legend>
      <fieldset class="finish-setting">
        <legend>Finish</legend>
        <div class="finish-options">
          <label>
            <input
              type="radio"
              name="quick-add-finish"
              value="default"
              :checked="settings.finish === undefined"
              @change="chooseFinish('default')"
            >
            Print Default
          </label>
          <label>
            <input
              type="radio"
              name="quick-add-finish"
              value="foil"
              :checked="settings.finish === 'foil'"
              @change="chooseFinish('foil')"
            >
            Foil
          </label>
        </div>
      </fieldset>
      <div class="field">
        <label for="quick-add-condition">Condition</label>
        <select
          id="quick-add-condition"
          :value="condition"
          @change="chooseCondition"
        >
          <option
            v-for="option in conditions"
            :key="option.value"
            :value="option.value"
          >
            {{ option.label }}
          </option>
        </select>
      </div>
      <div class="field">
        <label for="quick-add-set">Set</label>
        <select
          id="quick-add-set"
          :value="settings.set ?? ''"
          @change="chooseSet"
        >
          <option value="">
            Any Set
          </option>
          <option
            v-for="set in setOptions ?? []"
            :key="set.code"
            :value="set.code"
          >
            {{ set.code }} · {{ set.name }}
          </option>
        </select>
      </div>
    </fieldset>

    <div class="quick-add-entry">
      <div class="field">
        <label
          id="quick-add-name-label"
          for="quick-add-name"
        >Card Name</label>
        <input
          id="quick-add-name"
          ref="name-field"
          v-model="text"
          type="text"
          role="combobox"
          autocomplete="off"
          spellcheck="false"
          aria-autocomplete="list"
          aria-controls="quick-add-options"
          :aria-expanded="expanded ? 'true' : 'false'"
          :aria-activedescendant="activeOption?.id"
          aria-describedby="quick-add-hint quick-add-results"
          @keydown="onKeydown"
        >
        <p
          id="quick-add-hint"
          class="field-hint"
        >
          ↑↓ choose · Enter add one copy · → pick another print · Shift+Enter open the add dialog
        </p>
        <ul
          v-show="expanded"
          id="quick-add-options"
          class="quick-add-options"
          role="listbox"
          aria-labelledby="quick-add-name-label"
          @mousedown.prevent
        >
          <li
            v-for="(option, index) in options"
            :id="option.id"
            :key="option.id"
            class="quick-add-option"
            role="option"
            :aria-selected="index === active ? 'true' : 'false'"
            @click="choose(index)"
          >
            <span class="option-name">{{ option.card?.name ?? option.print.name }} · {{ printLabel(option.print) }}</span>
            <template v-if="option.card !== null && option.card.printCount > 1">
              {{ ' ' }}
              <span class="option-detail">({{ option.card.printCount }} prints)</span>
            </template>
            <template v-if="option.card !== null && ownedText(option.card) !== ''">
              {{ ' ' }}
              <span class="option-owned">{{ ownedText(option.card) }}</span>
            </template>
          </li>
        </ul>
        <p
          id="quick-add-results"
          class="field-hint"
          role="status"
        >
          <template v-if="noMatch">
            No cards match “{{ text.trim() }}”.
          </template>
          <template v-else-if="searchFailed">
            The card search failed. Press Enter to try again.
          </template>
        </p>
      </div>

      <div class="quick-add-actions">
        <button
          type="button"
          class="button"
          @click="pressAdd"
        >
          Add One
        </button>
        <button
          v-if="activeOption?.card"
          type="button"
          class="button button-secondary"
          @click="pressOtherPrints"
        >
          Other Prints
        </button>
        <RouterLink
          v-if="activeOption !== null"
          class="button button-secondary"
          :to="fullForm(activeOption.print)"
        >
          Full Form
        </RouterLink>
      </div>
      <p
        class="quick-add-status"
        role="status"
      >
        {{ status }}
      </p>
    </div>

    <section
      class="quick-add-log"
      aria-labelledby="quick-add-log-title"
    >
      <h2 id="quick-add-log-title">
        Added This Visit
      </h2>
      <p class="log-summary">
        {{ copyCount(copiesAdded) }} added
      </p>
      <p v-if="log.length === 0">
        Nothing added yet.
      </p>
      <ol
        v-else
        class="log-rows"
      >
        <li
          v-for="row in log"
          :key="row.id"
          class="log-row"
        >
          <template v-if="row.state === 'added'">
            <span class="log-print">{{ row.entry.print.name }} · {{ printLabel(row.entry.print) }} · {{ finishLabel(row.entry.finish) }} · {{ conditionLabel(row.entry.condition) }}</span>
            {{ ' ' }}
            <span class="log-result">Now {{ formatCount(row.entry.printCopyCount ?? 1) }} owned</span>
            {{ ' ' }}
            <button
              type="button"
              class="button button-secondary"
              :aria-label="`Undo ${row.entry.print.name} ${printLabel(row.entry.print)}`"
              :aria-disabled="row.undoing ? 'true' : undefined"
              @click="undo(row)"
            >
              Undo
            </button>
          </template>
          <template v-else>
            <span class="log-print">{{ row.entry.print.name }} · {{ printLabel(row.entry.print) }}</span>
            {{ ' ' }}
            <span class="log-result">{{ rowResults[row.state] }}</span>
          </template>
        </li>
      </ol>
    </section>
  </section>
</template>

<style scoped>
.quick-add-page {
  width: 100%;
  min-width: 0;
}

.quick-add-settings,
.finish-setting {
  min-width: 0;
  margin: 0;
  padding: 0;
  border: 0;
}

.quick-add-settings {
  display: grid;
  gap: var(--space-lg);
  margin-top: var(--space-xxl);
  padding: var(--pad-panel);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.quick-add-settings > legend {
  padding: 0 var(--space-xs);
  color: var(--text-strong);
  font-weight: var(--weight-strong);
}

.quick-add-settings .field {
  min-width: 0;
  margin-top: 0;
}

/* A select is as wide as its longest option; long set names must not widen the page. */
.quick-add-settings select {
  width: 100%;
  min-width: 0;
}

.finish-setting legend {
  margin-bottom: var(--space-sm);
  padding: 0;
  font-weight: var(--weight-label);
}

.finish-options {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-sm) var(--space-lg);
}

.finish-options label {
  display: inline-flex;
  min-height: var(--control-height);
  align-items: center;
  gap: var(--space-xs);
}

.quick-add-entry {
  max-width: var(--width-form);
}

.quick-add-options {
  margin: 0;
  padding: var(--space-xxs);
  list-style: none;
  border: 1px solid var(--control-border);
  border-radius: var(--radius-sm);
  background: var(--surface-sunken);
}

.quick-add-option {
  padding: var(--space-sm) var(--space-md);
  border-radius: var(--radius-xs);
  color: var(--text);
  line-height: var(--leading-snug);
  cursor: pointer;
  overflow-wrap: anywhere;
}

.quick-add-option[aria-selected="true"] {
  outline: var(--focus-width) solid var(--focus);
  outline-offset: calc(-1 * var(--focus-width));
  color: var(--text-strong);
  background: var(--surface-raised);
}

.option-name {
  font-weight: var(--weight-strong);
}

.option-detail,
.option-owned {
  color: var(--muted);
  font-size: var(--type-sm);
}

.quick-add-actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-sm);
  margin-top: var(--space-lg);
}

.quick-add-status {
  margin: var(--space-lg) 0 0;
  color: var(--danger-text);
}

.quick-add-status:empty {
  position: absolute;
  width: 1px;
  height: 1px;
  overflow: hidden;
  clip-path: inset(50%);
}

.quick-add-log {
  max-width: var(--width-form);
  margin-top: var(--space-section);
}

.log-summary {
  margin: var(--space-sm) 0 0;
  color: var(--muted);
}

.log-rows {
  display: grid;
  gap: var(--space-sm);
  margin: var(--space-lg) 0 0;
  padding: 0;
  list-style: none;
}

.log-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-sm) var(--space-md);
  padding: var(--space-md) var(--space-lg);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--surface);
  overflow-wrap: anywhere;
}

.log-print {
  color: var(--text-strong);
  font-weight: var(--weight-strong);
}

.log-result {
  color: var(--muted);
}

@media (width >= 48rem) {
  .quick-add-settings {
    grid-template-columns: repeat(3, minmax(0, 1fr));
    align-items: start;
  }
}
</style>
