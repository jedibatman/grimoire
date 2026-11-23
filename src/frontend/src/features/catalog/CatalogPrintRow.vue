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
  gap: 0.75rem;
  padding: 0.55rem 0.8rem;
  border: 1px solid var(--border);
  border-radius: 0.55rem;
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
  gap: 0.25rem 0.6rem;
}

.print-row-title {
  font-weight: 650;
  overflow-wrap: anywhere;
}

.print-row-code {
  color: var(--muted);
  font-size: 0.8rem;
}

.print-row-tag {
  padding: 0.05rem 0.4rem;
  border: 1px solid var(--control-border);
  border-radius: 0.35rem;
  color: var(--muted);
  font-size: 0.7rem;
  font-weight: 700;
  letter-spacing: 0.08em;
  text-transform: uppercase;
}
</style>
