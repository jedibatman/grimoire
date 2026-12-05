<script setup lang="ts">
import { computed, ref, useTemplateRef } from 'vue'

import type { CatalogFilterOptions } from '@/api'

import { colorLabel, colorOptions, formatLabel } from './presentation'
import type { CatalogFilterKey, CatalogListState } from './urlState'

const props = defineProps<{
  state: CatalogListState
  /** The offered options, or `null` while they load or when they could not be read. */
  options: CatalogFilterOptions | null
  optionsStatus: 'loading' | 'ready' | 'failed'
}>()

const emit = defineEmits<{ toggle: [key: CatalogFilterKey, value: string]; retryOptions: [] }>()

const dialog = useTemplateRef<HTMLDialogElement>('dialog')
const setSearch = ref('')
const typeSearch = ref('')
let opener: HTMLElement | null = null

/** Opens the dialog modally and remembers the control to return focus to. */
function open(from: HTMLElement | null): void {
  opener = from
  const element = dialog.value
  if (!element || element.open) {
    return
  }
  if (typeof element.showModal === 'function') {
    element.showModal()
  } else {
    element.setAttribute('open', '')
  }
}

function close(): void {
  const element = dialog.value
  if (element?.open) {
    if (typeof element.close === 'function') {
      element.close()
    } else {
      element.removeAttribute('open')
    }
    // Settle focus now rather than on the queued close event; the event's call then does nothing.
    onClosed()
  }
}

/**
 * Escape, the close button, or `close()`: focus goes back to the Filters button.
 * The returned focus always shows its indicator, even after a pointer click on the close button:
 * the browser's own dialog focus restore runs first and, after a click, leaves the opener
 * focused without `:focus-visible`, where a second `focus()` would change nothing.
 */
function onClosed(): void {
  const target = opener
  opener = null
  if (target === null) {
    return
  }
  if (document.activeElement === target && !target.matches(':focus-visible')) {
    target.blur()
  }
  target.focus({ focusVisible: true })
}

defineExpose({ open, close })

// Shows 18 sets, or up to 24 that match the set search.
const visibleSets = computed(() => {
  const sets = props.options?.sets ?? []
  const query = setSearch.value.trim().toLowerCase()
  if (query === '') {
    // A chosen set past the first 18 stays listed, so it can be cleared here too.
    const shown = sets.slice(0, 18)
    return [...shown, ...sets.slice(18).filter((set) => props.state.sets.includes(set.code.toUpperCase()))]
  }
  return sets
    .filter((set) => set.name.toLowerCase().includes(query) || set.code.toLowerCase().includes(query))
    .slice(0, 24)
})

const visibleTypes = computed(() => {
  const types = props.options?.types ?? []
  const query = typeSearch.value.trim().toLowerCase()
  return query === '' ? types : types.filter((type) => type.toLowerCase().includes(query))
})
</script>

<template>
  <dialog
    ref="dialog"
    class="filters-dialog"
    aria-labelledby="catalog-filters-title"
    aria-describedby="catalog-filters-description"
    @close="onClosed"
  >
    <div class="filters-header">
      <h2 id="catalog-filters-title">
        Filters
      </h2>
      <button
        type="button"
        class="button button-secondary"
        @click="close"
      >
        Done
      </button>
    </div>
    <p
      id="catalog-filters-description"
      class="filters-hint"
    >
      Narrow results by local print and Oracle metadata. Changes apply as you choose them.
    </p>

    <div
      v-if="optionsStatus !== 'ready'"
      class="filters-options-state"
      role="status"
    >
      <template v-if="optionsStatus === 'loading'">
        Loading filter options…
      </template>
      <template v-else>
        Filter options could not be loaded.
        <button
          type="button"
          class="button button-secondary"
          @click="emit('retryOptions')"
        >
          Retry
        </button>
      </template>
    </div>

    <div class="filters-grid">
      <fieldset class="filter-group">
        <legend>Sets</legend>
        <p class="filters-hint">
          Match Oracle cards that have at least one local print from these sets.
        </p>
        <label
          class="filter-search-label"
          for="catalog-set-search"
        >Search sets</label>
        <input
          id="catalog-set-search"
          v-model="setSearch"
          type="search"
          autocomplete="off"
        >
        <ul class="filter-checks">
          <li
            v-for="set in visibleSets"
            :key="set.code"
          >
            <label>
              <input
                type="checkbox"
                :checked="state.sets.includes(set.code.toUpperCase())"
                @change="emit('toggle', 'sets', set.code)"
              >
              <span>{{ set.name }}</span>
              <span class="filter-code">{{ set.code.toUpperCase() }}</span>
            </label>
          </li>
        </ul>
      </fieldset>

      <fieldset class="filter-group">
        <legend>Card Type</legend>
        <p class="filters-hint">
          Match the Oracle card by its top-level type.
        </p>
        <label
          class="filter-search-label"
          for="catalog-type-search"
        >Search card types</label>
        <input
          id="catalog-type-search"
          v-model="typeSearch"
          type="search"
          autocomplete="off"
        >
        <ul class="filter-checks">
          <li
            v-for="type in visibleTypes"
            :key="type"
          >
            <label>
              <input
                type="checkbox"
                :checked="state.types.includes(type.toLowerCase())"
                @change="emit('toggle', 'types', type)"
              >
              <span>{{ type }}</span>
            </label>
          </li>
        </ul>
      </fieldset>

      <div
        class="filter-group"
        role="group"
        aria-labelledby="catalog-rarity-title"
      >
        <h3 id="catalog-rarity-title">
          Rarity
        </h3>
        <p class="filters-hint">
          Match Oracle cards when one of their prints uses these rarities.
        </p>
        <div class="filter-toggles">
          <button
            v-for="rarity in options?.rarities ?? []"
            :key="rarity"
            type="button"
            class="filter-toggle"
            :aria-pressed="state.rarities.includes(rarity.toLowerCase()) ? 'true' : 'false'"
            @click="emit('toggle', 'rarities', rarity)"
          >
            {{ formatLabel(rarity) }}
          </button>
        </div>
      </div>

      <div
        class="filter-group"
        role="group"
        aria-labelledby="catalog-color-title"
      >
        <h3 id="catalog-color-title">
          Color Identity
        </h3>
        <p class="filters-hint">
          Match Oracle cards by color identity. Colorless alone matches cards with no colors.
        </p>
        <div class="filter-toggles">
          <button
            v-for="color in colorOptions"
            :key="color"
            type="button"
            class="filter-toggle"
            :data-color="color"
            :aria-pressed="state.colors.includes(color) ? 'true' : 'false'"
            @click="emit('toggle', 'colors', color)"
          >
            {{ colorLabel(color) }}
          </button>
        </div>
      </div>
    </div>
  </dialog>
</template>

<style scoped>
.filters-dialog {
  width: min(100% - 2rem, 56rem);
  max-height: min(100% - 2rem, 48rem);
  padding: var(--pad-overlay);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  color: var(--text);
  background: var(--surface);
  box-shadow: var(--elevation-overlay);
}

.filters-dialog::backdrop {
  background: var(--backdrop);
}

.filters-header {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-md);
}

.filters-hint {
  margin: var(--space-xs) 0 0;
  color: var(--muted);
  font-size: var(--type-sm);
  line-height: var(--leading-snug);
}

.filters-options-state {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-md);
  margin-top: var(--space-lg);
  color: var(--muted);
}

.filters-grid {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: var(--space-xxl);
  margin-top: var(--space-xl);
}

.filter-group {
  min-width: 0;
  margin: 0;
  padding: 0;
  border: 0;
}

.filter-group legend,
.filter-group h3 {
  margin: 0;
  padding: 0;
  color: var(--text-strong);
  font-size: var(--type-md);
  font-weight: var(--weight-strong);
}

.filter-search-label {
  display: block;
  margin-top: var(--space-md);
  font-weight: var(--weight-label);
}

.filter-group input[type="search"] {
  width: 100%;
  margin-top: var(--space-xs);
}

.filter-checks {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(min(100%, 14rem), 1fr));
  gap: var(--space-xxs) var(--space-lg);
  max-height: 16rem;
  margin: var(--space-md) 0 0;
  padding: 0;
  overflow-y: auto;
  list-style: none;
}

.filter-checks label {
  display: flex;
  align-items: center;
  gap: var(--space-sm);
  min-height: var(--control-height);
  overflow-wrap: anywhere;
}

.filter-checks input {
  width: 1.15rem;
  height: 1.15rem;
  flex: none;
  accent-color: var(--accent);
}

.filter-code {
  color: var(--muted);
  font-size: var(--type-xs);
}

.filter-toggles {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-sm);
  margin-top: var(--space-md);
}

.filter-toggle {
  min-height: var(--control-height);
  padding: var(--space-sm) var(--space-lg);
  border: 1px solid var(--control-border);
  border-radius: var(--radius-sm);
  color: var(--text);
  background: var(--surface-raised);
  font: inherit;
  cursor: pointer;
}

.filter-toggle[aria-pressed="true"] {
  border-color: var(--accent);
  color: var(--on-accent);
  background: var(--accent);
  font-weight: var(--weight-strong);
}

@media (width >= 48rem) {
  .filters-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}
</style>
