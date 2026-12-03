<script setup lang="ts">
import type { GlossaryRule } from '@/api'

import { exampleText } from './presentation'

defineProps<{ rules: readonly GlossaryRule[] }>()

/** Nesting shows as indentation, capped so deep subrules still fit a phone. */
function indent(depth: number): string {
  return `${String(Math.min(Math.max(depth, 0), 3) * 1.25)}rem`
}
</script>

<template>
  <!-- Text only: rule bodies and examples are interpolated, never parsed as markup. -->
  <ol class="rule-list">
    <li
      v-for="rule in rules"
      :key="rule.number"
      class="rule"
      :style="{ marginInlineStart: indent(rule.depth) }"
    >
      <p class="rule-line">
        <span class="rule-number">{{ rule.number }}</span>
        <span class="rule-text">{{ rule.text }}</span>
      </p>
      <div
        v-for="(example, index) in rule.examples"
        :key="index"
        class="rule-example"
      >
        <p class="example-label">
          Example
        </p>
        <p class="example-text">
          {{ exampleText(example) }}
        </p>
      </div>
    </li>
  </ol>
</template>

<style scoped>
.rule-list {
  display: grid;
  gap: 0.9rem;
  margin: 0;
  padding: 0;
  list-style: none;
}

.rule {
  min-width: 0;
}

.rule-line {
  display: flex;
  flex-wrap: wrap;
  gap: 0.25rem 0.75rem;
  margin: 0;
  line-height: 1.55;
}

.rule-number {
  flex: 0 0 auto;
  max-width: 100%;
  color: var(--text-strong);
  font-weight: 700;
  font-variant-numeric: tabular-nums;
  overflow-wrap: anywhere;
}

.rule-text {
  flex: 1 1 16rem;
  min-width: 0;
  /* Keeps a rule's continuation lines on their own lines. */
  white-space: pre-line;
  overflow-wrap: anywhere;
}

.rule-example {
  margin: 0.5rem 0 0;
  padding: 0.5rem 0.75rem;
  border-left: 0.25rem solid var(--control-border);
  background: var(--surface-raised);
}

.example-label {
  margin: 0;
  color: var(--muted);
  font-size: 0.75rem;
  font-weight: 700;
  letter-spacing: 0.08em;
  text-transform: uppercase;
}

.example-text {
  margin: 0.25rem 0 0;
  line-height: 1.55;
  white-space: pre-line;
  overflow-wrap: anywhere;
}
</style>
