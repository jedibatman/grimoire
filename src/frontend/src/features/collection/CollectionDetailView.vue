<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, inject, useTemplateRef, watch, watchEffect } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'

import type { ApiProblem } from '@/api'
import { collectionCardActionsSlotKey } from '@/shared/collectionExtensions'
import { normalizeUuid } from '@/shared/collectionUrlContext'
import { useFocusRecovery } from '@/shared/focusRecovery'

import CollectionProblem from './CollectionProblem.vue'
import { conditionLabel, finishLabel, gameLabel, sourceLabel, valueLabel } from './presentation'
import { emitProductEvent } from './productEvents'
import { collectionItemQuery, useOwner } from './queries'

const route = useRoute()
const router = useRouter()
const owner = useOwner()
// What other features add to the action row, in order; nothing when none do.
const cardActions = inject(collectionCardActionsSlotKey, [])

const rawId = computed(() => String(route.params['id'] ?? ''))
/** Only the hyphenated UUID form reaches the server; anything else is not found here. */
const id = computed(() => normalizeUuid(rawId.value))

// The detail route takes no parameters.
watch(
  () => route.query,
  (query) => {
    if (route.name === 'collection-card' && Object.keys(query).length > 0) {
      void router.replace({ name: 'collection-card', params: { id: rawId.value } })
    }
  },
  { immediate: true },
)

// Entering the route for a card, not a query change on it.
watch(
  id,
  (cardId) => {
    if (cardId !== null) {
      emitProductEvent({ eventName: 'value_surface_engaged', surface: 'card_show', valueIntent: 'card_detail', metadata: { cardId } })
    }
  },
  { immediate: true },
)

const item = useQuery(() => ({
  ...collectionItemQuery(owner.value, id.value ?? ''),
  enabled: owner.value !== '' && id.value !== null,
}))

const notFound: ApiProblem = { kind: 'not-found', status: 404, title: null, traceId: null }
const problem = computed<{ problem: ApiProblem | null } | null>(() => {
  if (id.value === null) {
    return { problem: notFound }
  }
  if (item.isError.value) {
    return { problem: null }
  }
  const outcome = item.data.value
  return outcome && !outcome.ok ? { problem: outcome.problem } : null
})
const loaded = computed(() => (item.data.value?.ok ? item.data.value.data : null))
const card = computed(() => (problem.value === null ? (loaded.value?.data ?? null) : null))
const print = computed(() => loaded.value?.print ?? null)

const heading = computed(() => {
  if (problem.value?.problem?.kind === 'not-found') {
    return 'Card Not Found'
  }
  return card.value?.name ?? 'Collection Card'
})

const statusText = computed(() => {
  if (problem.value) {
    return item.isFetching.value ? 'Checking the collection again…' : 'The card could not be shown.'
  }
  return card.value ? `Showing ${card.value.name}.` : 'Loading card…'
})

watchEffect(() => {
  if (card.value) {
    document.title = `${card.value.name} · Grimoire`
  }
})

const pageRoot = useTemplateRef<HTMLElement>('page-root')
const title = useTemplateRef<HTMLElement>('title')
useFocusRecovery(() => [problem.value, card.value], pageRoot, title)
</script>

<template>
  <article
    ref="page-root"
    class="collection-page"
    aria-labelledby="collection-detail-title"
  >
    <header class="collection-header">
      <RouterLink
        class="text-link"
        :to="{ name: 'collection' }"
      >
        Back To Collection
      </RouterLink>
      <h1
        id="collection-detail-title"
        ref="title"
        tabindex="-1"
      >
        {{ heading }}
      </h1>
      <p
        v-if="card"
        class="lede"
      >
        {{ gameLabel(card.game) }} entry owned by your internal Grimoire account.
      </p>
    </header>

    <p
      class="collection-status"
      role="status"
      aria-live="polite"
    >
      {{ statusText }}
    </p>

    <CollectionProblem
      v-if="problem"
      :problem="problem.problem"
      :retrying="item.isFetching.value"
      @retry="item.refetch()"
    />

    <template v-else-if="card">
      <div class="detail-actions">
        <RouterLink
          v-if="print"
          class="button button-secondary"
          :to="{ name: 'catalog-card', params: { id: print.oracle_card_id } }"
        >
          Catalog details
        </RouterLink>
        <RouterLink
          class="button"
          :to="{ name: 'collection-edit', params: { id: card.id }, query: { return_to: 'show' } }"
        >
          Edit card
        </RouterLink>
        <component
          :is="action"
          v-for="(action, index) in cardActions"
          :key="index"
          :group-id="card.id"
          :catalog-print-id="card.catalog_print_id"
          :oracle-card-id="print?.oracle_card_id ?? null"
          :name="card.name"
        />
      </div>

      <dl class="detail-list">
        <div>
          <dt>Game</dt>
          <dd>{{ gameLabel(card.game) }}</dd>
        </div>
        <div>
          <dt>Source</dt>
          <dd>{{ sourceLabel(card, true) }}</dd>
        </div>
        <div>
          <dt>Set code</dt>
          <dd>{{ card.set_code || '—' }}</dd>
        </div>
        <div>
          <dt>Collector number</dt>
          <dd>{{ card.collector_number || '—' }}</dd>
        </div>
        <div>
          <dt>Copies</dt>
          <dd>{{ card.copy_count }}</dd>
        </div>
        <div>
          <dt>Finish</dt>
          <dd>{{ finishLabel(card.finish) }}</dd>
        </div>
        <div>
          <dt>Condition</dt>
          <dd>{{ conditionLabel(card.condition) }}</dd>
        </div>
        <div>
          <dt>Unit price</dt>
          <dd>{{ card.unit_price_usd_display ?? '—' }}</dd>
        </div>
        <div>
          <dt>Estimated value</dt>
          <dd>{{ valueLabel(card) }}</dd>
        </div>
        <div>
          <dt>Notes</dt>
          <dd>{{ card.notes || '—' }}</dd>
        </div>
        <div v-if="card.catalog_print_id">
          <dt>Catalog print ID</dt>
          <dd><code>{{ card.catalog_print_id }}</code></dd>
        </div>
        <div>
          <dt>Record ID</dt>
          <dd><code>{{ card.id }}</code></dd>
        </div>
      </dl>
    </template>
  </article>
</template>

<style scoped>
.collection-header h1 {
  margin-top: var(--space-lg);
  overflow-wrap: anywhere;
}

.collection-status {
  margin: var(--space-lg) 0 0;
  color: var(--muted);
}

.detail-actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-md);
  margin-top: var(--space-xxl);
}

.detail-actions .button {
  display: inline-flex;
  align-items: center;
  text-decoration: none;
}

.detail-list {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 14rem), 1fr));
  gap: 1px;
  /* A width, not a max-width: a definite max-width sizes the auto-fit columns for 48rem even when
     the list is measured for its narrowest width, which widened the whole page on a phone. */
  width: min(100%, 48rem);
  margin: var(--space-xxl) 0 0;
  overflow: hidden;
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--border);
}

.detail-list div {
  min-width: 0;
  padding: var(--space-lg);
  background: var(--surface);
}

.detail-list dt {
  color: var(--muted);
  font-size: var(--type-xs);
  letter-spacing: var(--tracking-caps);
  text-transform: uppercase;
}

.detail-list dd {
  margin: var(--space-xs) 0 0;
  color: var(--text-strong);
  font-weight: var(--weight-label);
  overflow-wrap: anywhere;
}
</style>
