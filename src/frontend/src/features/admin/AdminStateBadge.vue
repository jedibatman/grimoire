<script setup lang="ts">
import { computed } from 'vue'

import { stateTone } from './presentation'

const props = defineProps<{
  /** A job state, for the tone; or pass `tone` directly. */
  state?: string
  tone?: 'success' | 'info' | 'warning' | 'danger' | 'neutral'
  label: string
}>()

const resolvedTone = computed(() => props.tone ?? (props.state === undefined ? 'neutral' : stateTone(props.state)))
</script>

<template>
  <span
    class="state-badge"
    :class="`state-badge-${resolvedTone}`"
  >{{ label }}</span>
</template>

<style scoped>
.state-badge {
  display: inline-block;
  padding: 0.1rem 0.6rem;
  border: 1px solid var(--border);
  border-radius: 999px;
  color: var(--text-strong);
  font-size: 0.85rem;
  font-weight: 650;
}

.state-badge-success {
  border-color: var(--success);
  color: var(--success-text);
}

.state-badge-info {
  border-color: var(--info);
}

.state-badge-warning {
  border-color: var(--warning);
  color: var(--warning-text);
}

.state-badge-danger {
  border-color: var(--danger);
  color: var(--danger-text);
}
</style>
