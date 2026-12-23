<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink, type LocationQueryRaw } from 'vue-router'

import type { CatalogPrint } from '@/api'
import SetBadge from '@/shared/cards/SetBadge.vue'

import { printRowTitle } from './presentation'
import { variationRootId } from './prints'

const props = defineProps<{
  print: CatalogPrint
  /** The list's search state, passed along so Back To Search still restores it. */
  context: LocationQueryRaw
  selectedPrintId: string | null
  selectedRootId: string | null
  showCollectorNumber: boolean
  variant?: boolean
}>()

const selected = computed(() => props.selectedPrintId === props.print.id)
const related = computed(() => !selected.value && props.selectedRootId === variationRootId(props.print))
// The visible pieces sit side by side without separators; the name reads "Set #1, SET, Variant".
const label = computed(() =>
  [
    printRowTitle(props.print, props.showCollectorNumber),
    props.print.set_code.toUpperCase(),
    ...(props.variant ? ['Variant'] : []),
    ...(selected.value ? ['Shown'] : []),
  ].join(', '),
)
</script>

<template>
  <RouterLink
    class="print-row"
    :to="{ name: 'catalog-print', params: { id: print.id }, query: context }"
    :aria-label="label"
    :aria-current="selected ? 'true' : undefined"
    :data-related="related ? 'true' : undefined"
  >
    <SetBadge
      :set-code="print.set_code"
      :icon-svg-uri="print.icon_svg_uri"
      :rarity="print.rarity"
    />
    <!-- The spaces between the pieces keep the visible words apart, so the visible text stays
         inside the link's name (axe label-content-name-mismatch, WCAG 2.5.3). -->
    <span class="print-row-text">
      <span class="print-row-title">{{ printRowTitle(print, showCollectorNumber) }}</span>
      {{ ' ' }}
      <span class="print-row-code">{{ print.set_code.toUpperCase() }}</span>
      <template v-if="variant">
        {{ ' ' }}
        <span class="print-row-tag">Variant</span>
      </template>
      <template v-if="selected">
        {{ ' ' }}
        <span class="print-row-tag">Shown</span>
      </template>
    </span>
  </RouterLink>
</template>

<style scoped>
.print-row {
  display: flex;
  min-height: 3.25rem;
  align-items: center;
  gap: var(--space-md);
  padding: var(--space-sm) var(--space-md);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  color: var(--text);
  background: var(--surface);
  text-decoration: none;
}

.print-row:hover {
  border-color: var(--control-border);
}

.print-row[aria-current="true"] {
  border-color: var(--accent);
  background: var(--surface-raised);
}

.print-row[data-related="true"] {
  border-color: var(--control-border);
}

.print-row-text {
  display: flex;
  min-width: 0;
  flex-wrap: wrap;
  align-items: baseline;
  gap: var(--space-xxs) var(--space-sm);
}

.print-row-title {
  font-weight: var(--weight-label);
  overflow-wrap: anywhere;
}

.print-row-code {
  color: var(--muted);
  font-size: var(--type-xs);
}

.print-row-tag {
  padding: var(--space-hair) var(--space-xs);
  border: 1px solid var(--control-border);
  border-radius: var(--radius-xs);
  color: var(--muted);
  font-size: var(--type-xs);
  font-weight: var(--weight-strong);
  letter-spacing: var(--tracking-caps);
  text-transform: uppercase;
}
</style>
