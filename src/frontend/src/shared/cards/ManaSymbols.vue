<script setup lang="ts">
import type { CatalogSymbolToken } from '@/api'

import { safeHttpsUrl } from './presentation'

withDefaults(
  defineProps<{
    tokens: readonly CatalogSymbolToken[]
    size?: 'inline' | 'sm' | 'lg'
  }>(),
  { size: 'sm' },
)

/** The symbol's English reading, or its own text without braces. */
function spoken(token: CatalogSymbolToken): string {
  return token.english ?? token.symbol.replace(/[{}]/gu, '')
}
</script>

<template>
  <span
    class="mana-symbols"
    :data-size="size"
  >
    <span
      v-for="(token, index) in tokens"
      :key="`${index}-${token.symbol}`"
      class="mana-symbol"
      :title="token.english ?? undefined"
    >
      <img
        v-if="safeHttpsUrl(token.svg_uri)"
        :src="safeHttpsUrl(token.svg_uri) ?? undefined"
        :alt="spoken(token)"
        loading="lazy"
        referrerpolicy="no-referrer"
      >
      <span
        v-else
        class="mana-symbol-text"
        :aria-label="spoken(token)"
        role="img"
      >{{ token.symbol.replace(/[{}]/gu, '') }}</span>
    </span>
  </span>
</template>

<style scoped>
.mana-symbols {
  display: inline-flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-xxs);
  vertical-align: middle;
}

.mana-symbol {
  display: inline-flex;
  flex: none;
  width: 1.25rem;
  height: 1.25rem;
  align-items: center;
  justify-content: center;
}

[data-size="inline"] .mana-symbol {
  width: 1.05rem;
  height: 1.05rem;
}

[data-size="lg"] .mana-symbol {
  width: 1.6rem;
  height: 1.6rem;
}

.mana-symbol img {
  display: block;
  width: 100%;
  height: 100%;
}

.mana-symbol-text {
  display: inline-flex;
  min-width: 100%;
  height: 100%;
  align-items: center;
  justify-content: center;
  padding-inline: var(--space-xxs);
  border: 1px solid var(--control-border);
  border-radius: var(--radius-pill);
  color: var(--text);
  background: var(--surface-raised);
  font-size: var(--type-micro);
  font-weight: var(--weight-strong);
}
</style>
