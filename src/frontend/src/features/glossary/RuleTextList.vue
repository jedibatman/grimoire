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
  gap: var(--space-lg);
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
  gap: var(--space-xxs) var(--space-md);
  margin: 0;
  line-height: var(--leading-body);
}

.rule-number {
  flex: 0 0 auto;
  max-width: 100%;
  color: var(--text-strong);
  font-weight: var(--weight-strong);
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
  margin: var(--space-sm) 0 0;
  padding: var(--space-sm) var(--space-md);
  border-left: var(--stripe-width) solid var(--control-border);
  background: var(--surface-raised);
}

.example-label {
  margin: 0;
  color: var(--muted);
  font-size: var(--type-xs);
  font-weight: var(--weight-strong);
  letter-spacing: var(--tracking-caps);
  text-transform: uppercase;
}

.example-text {
  margin: var(--space-xxs) 0 0;
  line-height: var(--leading-body);
  white-space: pre-line;
  overflow-wrap: anywhere;
}
</style>
