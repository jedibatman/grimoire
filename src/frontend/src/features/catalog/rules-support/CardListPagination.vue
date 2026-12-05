<script setup lang="ts">
import type { RouteLocationRaw } from 'vue-router'

import QueryLink from './QueryLink.vue'

/** The card list's own pagination, modelled on the catalog list's. */
defineProps<{
  page: number
  hasMore: boolean
  /** The address of another page of the same list. */
  pageTo: (page: number) => RouteLocationRaw
}>()

/** A page link navigated in the app; the list moves focus to its heading. */
const emit = defineEmits<{ paged: [] }>()
</script>

<template>
  <nav
    class="pagination"
    aria-label="Card list pages"
  >
    <QueryLink
      v-if="page > 1"
      :to="pageTo(page - 1)"
      rel="prev"
      @navigated="emit('paged')"
    >
      Previous Page
    </QueryLink>
    <span aria-current="page">Page {{ page }}</span>
    <QueryLink
      v-if="hasMore"
      :to="pageTo(page + 1)"
      rel="next"
      @navigated="emit('paged')"
    >
      Next Page
    </QueryLink>
  </nav>
</template>

<style scoped>
.pagination {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-lg);
  margin-top: var(--space-xxl);
}

.pagination :deep(a) {
  display: inline-flex;
  min-height: var(--control-height);
  align-items: center;
}

.pagination [aria-current="page"] {
  color: var(--muted);
}
</style>
