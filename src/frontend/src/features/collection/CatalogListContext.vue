<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'

import { normalize } from '@/shared/collectionUrlContext'

import { emitProductEvent } from './productEvents'
import { catalogSetOptionsQuery } from './queries'

/**
 * The collection's controls above the catalog list (the list-context slot): the way back to the
 * collection, the single-card and pack add contexts, the opened-set selector, and the manual-entry
 * fallback while the catalog is not ready. The opened set reaches the catalog only through
 * `selectOpenedSet`; this component never reads or writes the catalog's own parameters.
 */
const props = withDefaults(
  defineProps<{
    openedSets: readonly string[]
    selectOpenedSet: (code: string | null) => void
    /** The catalog answered that it is not imported yet. */
    catalogNotReady?: boolean
  }>(),
  { catalogNotReady: false },
)

const route = useRoute()
const router = useRouter()

const pack = computed(() => normalize(route.query).acquisition_context === 'pack')
const openedSet = computed(() => props.openedSets[0] ?? '')

const setOptions = useQuery(() => ({ ...catalogSetOptionsQuery(), enabled: pack.value }))
const sets = computed(() => (setOptions.data.value?.ok ? setOptions.data.value.data.sets : []))
const setsUnavailable = computed(
  () => pack.value && !setOptions.isFetching.value && (setOptions.isError.value || setOptions.data.value?.ok === false),
)

async function chooseContext(next: 'single_card' | 'pack'): Promise<void> {
  emitProductEvent({
    eventName: 'collection_add_context_selected',
    surface: 'catalog_index',
    acquisitionContext: next,
    metadata: { from: 'catalog_index' },
  })
  // Only this parameter changes here; the catalog canonicalizes the rest.
  await router.replace({ query: { ...route.query, acquisition_context: next } })
  if (next === 'single_card') {
    props.selectOpenedSet(null)
  }
}

function chooseSet(event: Event): void {
  const code = event.target instanceof HTMLSelectElement ? event.target.value : ''
  if (code !== '') {
    emitProductEvent({ eventName: 'pack_set_selected', surface: 'catalog_index', metadata: { setCode: code } })
  }
  props.selectOpenedSet(code === '' ? null : code)
}
</script>

<template>
  <section
    class="collection-context"
    aria-labelledby="collection-context-title"
  >
    <RouterLink
      class="text-link"
      :to="{ name: 'collection' }"
    >
      <span aria-hidden="true">←</span> Collection
    </RouterLink>

    <div class="context-heading">
      <div>
        <p class="eyebrow">
          Acquisition context
        </p>
        <h2 id="collection-context-title">
          {{ pack ? 'Pack add' : 'Single-card add' }}
        </h2>
        <p class="field-hint">
          {{
            pack
              ? 'Choose the opened set first so the catalog stays narrowed while you confirm each print.'
              : 'Search the catalog for one card at a time, then continue into the full collection form.'
          }}
        </p>
      </div>

      <!-- A native radio group: the checked radio is the current add context. -->
      <fieldset class="segmented">
        <legend class="visually-hidden">
          Add context
        </legend>
        <label>
          <input
            type="radio"
            name="collection-add-context"
            value="single_card"
            :checked="!pack"
            @change="chooseContext('single_card')"
          >
          <span>Single-card add</span>
        </label>
        <label>
          <input
            type="radio"
            name="collection-add-context"
            value="pack"
            :checked="pack"
            @change="chooseContext('pack')"
          >
          <span>Pack add</span>
        </label>
      </fieldset>
    </div>

    <div
      v-if="pack"
      class="field opened-set"
    >
      <label for="collection-opened-set">Opened set</label>
      <select
        id="collection-opened-set"
        :value="openedSet"
        aria-describedby="collection-opened-set-hint"
        @change="chooseSet"
      >
        <option value="">
          Choose the opened set
        </option>
        <!-- A set the URL names before the options load still shows as chosen. -->
        <option
          v-if="openedSet !== '' && !sets.some((set) => set.code.toUpperCase() === openedSet)"
          :value="openedSet"
        >
          {{ openedSet }}
        </option>
        <option
          v-for="set in sets"
          :key="set.code"
          :value="set.code.toUpperCase()"
        >
          {{ set.name }}
        </option>
      </select>
      <p
        id="collection-opened-set-hint"
        class="field-hint"
      >
        Pack add narrows the same browse and search flow to the opened set. You still review the
        exact print and then save owned-copy details.
      </p>
      <p
        v-if="setsUnavailable"
        class="field-error"
      >
        The set list could not be loaded.
      </p>
    </div>

    <p
      v-if="pack && openedSets.length === 0"
      class="notice"
    >
      Choose the opened set to narrow the pack-add search before selecting the exact print.
    </p>

    <div
      v-if="catalogNotReady"
      class="manual-fallback"
    >
      <RouterLink
        class="button"
        :to="{ name: 'collection-new', query: { game: 'other', acquisition_context: 'manual' } }"
      >
        Continue with manual entry
      </RouterLink>
    </div>
  </section>
</template>

<style scoped>
.collection-context {
  margin-top: var(--space-xxl);
  padding: var(--pad-panel);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.context-heading {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  justify-content: space-between;
  gap: var(--space-lg);
  margin-top: var(--space-lg);
}

.context-heading h2 {
  margin: var(--space-xxs) 0 var(--space-sm);
  font-size: var(--type-lg);
}

.context-heading .field-hint {
  margin: 0;
}

.opened-set select {
  justify-self: start;
  min-width: min(100%, 18rem);
}

.manual-fallback {
  margin-top: var(--space-lg);
}

.manual-fallback .button {
  display: inline-flex;
  align-items: center;
  text-decoration: none;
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

.segmented label:has(input:focus-visible) {
  outline: var(--focus-width) solid var(--focus);
  outline-offset: var(--focus-offset);
}

.segmented input:focus-visible {
  outline: none;
}
</style>
