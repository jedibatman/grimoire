<script setup lang="ts">
import type { CatalogOracleTextLine } from '@/api'
import ManaSymbols from '@/shared/cards/ManaSymbols.vue'

defineProps<{ lines: readonly CatalogOracleTextLine[] }>()
</script>

<template>
  <div class="oracle-text">
    <p
      v-for="(line, index) in lines"
      :key="index"
      :class="{ 'oracle-blank': line['blank?'] }"
    >
      <template
        v-for="(segment, segmentIndex) in line.segments"
        :key="segmentIndex"
      >
        <ManaSymbols
          v-if="segment.kind === 'symbol' && segment.token"
          :tokens="[segment.token]"
          size="inline"
        />
        <span v-else>{{ segment.text ?? '' }}</span>
      </template>
    </p>
  </div>
</template>

<style scoped>
.oracle-text p {
  margin: 0 0 var(--space-xs);
  line-height: var(--leading-relaxed);
  overflow-wrap: anywhere;
}

.oracle-text .oracle-blank {
  min-height: 0.75rem;
}
</style>
