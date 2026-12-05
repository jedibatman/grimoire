<script setup lang="ts">
import { computed } from 'vue'

import { safeHttpsUrl } from './presentation'

const props = withDefaults(
  defineProps<{
    setCode: string
    iconSvgUri: string | null
    size?: 'sm' | 'lg'
  }>(),
  { size: 'sm' },
)

const icon = computed(() => safeHttpsUrl(props.iconSvgUri))
</script>

<!--
  Decorative: the set name or code always sits next to the badge as text. Without an icon, the
  code is drawn by CSS rather than written as text, so it never joins the visible label of the
  link or panel around it (axe label-content-name-mismatch, WCAG 2.5.3).
-->
<template>
  <span
    class="set-badge"
    :data-size="size"
    aria-hidden="true"
  >
    <img
      v-if="icon"
      :src="icon"
      alt=""
      loading="lazy"
      referrerpolicy="no-referrer"
    >
    <span
      v-else
      class="set-badge-code"
      :data-code="setCode.toUpperCase()"
    />
  </span>
</template>

<style scoped>
.set-badge {
  display: inline-flex;
  flex: none;
  width: 2rem;
  height: 2rem;
  align-items: center;
  justify-content: center;
  overflow: hidden;
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  color: var(--set-badge-text);
  background: var(--set-badge-bg);
  font-size: var(--type-micro);
  font-weight: var(--weight-strong);
}

.set-badge[data-size="lg"] {
  width: 2.75rem;
  height: 2.75rem;
}

.set-badge-code::before {
  content: attr(data-code);
}

.set-badge img {
  width: 70%;
  height: 70%;
  object-fit: contain;
}
</style>
