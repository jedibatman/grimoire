<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink } from 'vue-router'

import type { CatalogRulesSupportCardStatus, CatalogRulesSupportFormatCounts } from '@/api'

import { count } from './presentation'
import { formatRoute, statusLabels } from './urlState'

const props = defineProps<{
  counts: CatalogRulesSupportFormatCounts
  /** Each count but legal links to the matching card list. */
  linked: boolean
}>()

const rows = computed(() => {
  const counts = props.counts
  const statusRow = (status: CatalogRulesSupportCardStatus, value: number) => ({ label: statusLabels[status], value, status })
  return [
    { label: 'Legal', value: counts.legal_cards, status: null },
    statusRow('covered', counts.covered_cards),
    statusRow('verified', counts.verified_cards),
    statusRow('not_supported', counts.not_supported_cards),
    statusRow('stale', counts.stale_cards),
    statusRow('not_assessed', counts.not_assessed_cards),
  ]
})
</script>

<template>
  <dl class="format-counts">
    <div
      v-for="row in rows"
      :key="row.label"
    >
      <dt>{{ row.label }}</dt>
      <dd>
        <RouterLink
          v-if="linked && row.status"
          :to="formatRoute(counts.key, { status: row.status, blocker: '', page: 1 })"
          :aria-label="`${count(row.value)} ${row.label.toLowerCase()} ${counts.label} cards`"
        >
          {{ count(row.value) }}
        </RouterLink>
        <template v-else>
          {{ count(row.value) }}
        </template>
      </dd>
    </div>
  </dl>
</template>

<style scoped>
.format-counts {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 0.6rem 1rem;
  margin: 1rem 0 0;
}

.format-counts dt {
  color: var(--muted);
  font-size: 0.78rem;
  letter-spacing: 0.06em;
  text-transform: uppercase;
}

.format-counts dd {
  margin: 0.15rem 0 0;
  font-size: 1.1rem;
  font-weight: 700;
}

.format-counts a {
  display: inline-flex;
  min-width: 2.75rem;
  min-height: 2.75rem;
  align-items: center;
}
</style>
