<script setup lang="ts">
import { RouterLink } from 'vue-router'

import { formatCount } from '@/shared/numbers'

/**
 * An owned count: "Owned: {n}" linking to the collection search for the card, or "Not Owned" as
 * plain text. The caller renders it only once the count is known.
 */
defineProps<{
  copies: number
  /** The card's name, searched for in the collection. */
  name: string
}>()
</script>

<template>
  <RouterLink
    v-if="copies > 0"
    class="owned-count owned-count-held"
    :to="{ name: 'collection', query: { q: name } }"
    :aria-label="`Owned: ${formatCount(copies)}, ${name} in your collection`"
  >
    Owned: {{ formatCount(copies) }}
  </RouterLink>
  <span
    v-else
    class="owned-count"
  >Not Owned</span>
</template>

<style scoped>
.owned-count {
  display: inline-flex;
  align-items: center;
  padding: var(--space-xxs) var(--space-sm);
  border: 1px solid var(--border);
  border-radius: var(--radius-pill);
  color: var(--muted);
  font-size: var(--type-sm);
  white-space: nowrap;
}

.owned-count-held {
  border-color: var(--accent);
  color: var(--link);
  font-weight: var(--weight-strong);
  text-decoration: none;
}

.owned-count-held:hover {
  color: var(--link-hover);
}
</style>
