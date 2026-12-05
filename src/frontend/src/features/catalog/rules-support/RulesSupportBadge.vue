<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed } from 'vue'

import { tierBadgeLabels } from './presentation'
import { rulesSupportCardQuery } from './queries'

const props = defineProps<{ cardId: string }>()

// The detail view starts this read beside the card; the badge and region share its cache entry and
// add no request of their own when they mount.
const query = useQuery(() => ({ ...rulesSupportCardQuery(props.cardId), refetchOnMount: false }))
const tier = computed(() => (query.data.value?.ok ? query.data.value.data.tier : null))

/**
 * Scrolls to and focuses the region without a route change: the detail view reacts to every
 * address change, and the router does not scroll to hashes. A modifier or middle click keeps the
 * browser's own behavior.
 */
function jump(event: MouseEvent): void {
  if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) {
    return
  }
  const region = document.getElementById('rules-support')
  if (!region) {
    return
  }
  event.preventDefault()
  region.scrollIntoView?.({ block: 'start' })
  region.focus({ preventScroll: true, focusVisible: true })
}
</script>

<template>
  <a
    v-if="tier"
    class="rules-badge"
    href="#rules-support"
    :data-tier="tier"
    @click="jump"
  >{{ tierBadgeLabels[tier] }}</a>
</template>

<style scoped>
.rules-badge {
  display: inline-flex;
  min-height: var(--control-height);
  align-items: center;
  padding: var(--space-xxs) var(--space-md);
  border: 1px solid var(--control-border);
  border-left-width: var(--stripe-width);
  border-radius: var(--radius-sm);
  color: var(--text-strong);
  background: var(--surface);
  font-weight: var(--weight-strong);
  text-decoration: none;
}

.rules-badge:hover {
  text-decoration: underline;
}

.rules-badge[data-tier="verified"],
.rules-badge[data-tier="covered"] {
  border-left-color: var(--success);
}

.rules-badge[data-tier="not_supported"] {
  border-left-color: var(--warning);
}
</style>
