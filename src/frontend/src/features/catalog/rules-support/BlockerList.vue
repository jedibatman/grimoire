<script setup lang="ts">
import type { CatalogRulesSupportRankedBlocker } from '@/api'

import { count, rulesText } from './presentation'
import QueryLink from './QueryLink.vue'
import { blockerRoute } from './urlState'

const props = defineProps<{
  format: string
  blockers: readonly CatalogRulesSupportRankedBlocker[]
  /** Show a capability blocker's rule numbers. */
  showRules?: boolean
  /** The blocker key the card list is filtered by, marked as current. */
  currentKey?: string
  /** Shown instead of an empty list. */
  emptyText: string
}>()

/** "12 cards", and for a capability blocker on the format page its rule numbers. */
function meta(blocker: CatalogRulesSupportRankedBlocker): string {
  const cards = `${count(blocker.cards)} ${blocker.cards === 1 ? 'card' : 'cards'}`
  const rules = props.showRules ? rulesText(blocker.rules) : null
  return rules ? `${cards} · ${rules}` : cards
}

/** A blocker link navigated in the app. */
const emit = defineEmits<{ selected: [] }>()
</script>

<template>
  <ol
    v-if="blockers.length > 0"
    class="blocker-list"
  >
    <li
      v-for="blocker in blockers"
      :key="blocker.key"
    >
      <QueryLink
        :to="blockerRoute(format, blocker.key)"
        :current="blocker.key === currentKey"
        @navigated="emit('selected')"
      >
        {{ blocker.label }}
      </QueryLink>
      <span class="blocker-meta">{{ ` ${meta(blocker)}` }}</span>
    </li>
  </ol>
  <p
    v-else
    class="blocker-empty"
  >
    {{ emptyText }}
  </p>
</template>

<style scoped>
.blocker-list {
  display: grid;
  gap: var(--space-xs);
  margin: 0;
  padding-inline-start: var(--space-xxl);
}

.blocker-list li {
  overflow-wrap: anywhere;
}

.blocker-list a {
  display: inline-flex;
  min-height: var(--control-height);
  align-items: center;
}

.blocker-list a[aria-current="page"] {
  font-weight: var(--weight-strong);
}

.blocker-meta {
  color: var(--muted);
  font-size: var(--type-sm);
}

.blocker-empty {
  margin: 0;
  color: var(--muted);
}
</style>
