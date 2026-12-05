<script setup lang="ts">
import type { GlossaryEngineStatus } from '@/api'

import { engineStatusLabels } from './presentation'

defineProps<{ status: GlossaryEngineStatus }>()
</script>

<template>
  <!-- The label carries the status; the border colour only repeats it. -->
  <span
    class="status-badge"
    :data-status="status"
  >{{ engineStatusLabels[status] }}</span>
</template>

<style scoped>
.status-badge {
  display: inline-block;
  padding: var(--space-hair) var(--space-sm);
  border: 1px solid var(--control-border);
  border-left-width: var(--stripe-width);
  border-radius: var(--radius-xs);
  color: var(--text-strong);
  background: var(--surface-raised);
  font-size: var(--type-sm);
  font-weight: var(--weight-strong);
  overflow-wrap: anywhere;
}

.status-badge[data-status="implemented"],
.status-badge[data-status="no_capability_needed"] {
  border-left-color: var(--success);
}

.status-badge[data-status="partial"],
.status-badge[data-status="not_implemented"] {
  border-left-color: var(--warning);
}
</style>
