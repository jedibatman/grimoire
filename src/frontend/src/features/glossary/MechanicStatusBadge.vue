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
  padding: 0.15rem 0.55rem;
  border: 1px solid var(--control-border);
  border-left-width: 0.35rem;
  border-radius: 0.35rem;
  color: var(--text-strong);
  background: var(--surface-raised);
  font-size: 0.85rem;
  font-weight: 700;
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
