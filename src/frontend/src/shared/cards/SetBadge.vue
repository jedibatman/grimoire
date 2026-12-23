<script setup lang="ts">
import { computed, useId } from 'vue'

import { safeHttpsUrl, setSymbolTint } from './presentation'

const props = withDefaults(
  defineProps<{
    setCode: string
    iconSvgUri: string | null
    /** The print's rarity, which tints the symbol; null leaves it plain. */
    rarity?: string | null
    size?: 'sm' | 'lg'
  }>(),
  { rarity: null, size: 'sm' },
)

const icon = computed(() => safeHttpsUrl(props.iconSvgUri))
/** Only the symbol is tinted: the code is text, which needs the badge's stronger text color. */
const tint = computed(() => (icon.value ? setSymbolTint(props.rarity) : null))
const filterId = `set-badge-tint-${useId().replace(/[^A-Za-z0-9_-]/gu, '-')}`
</script>

<!--
  Decorative: the set name or code always sits next to the badge as text. Without an icon, the
  code is drawn by CSS rather than written as text, so it never joins the visible label of the
  link or panel around it (axe label-content-name-mismatch, WCAG 2.5.3).

  CSS cannot color what an image file draws, so a tinted symbol goes through a filter that keeps
  its shape and replaces its color. The filter is part of the page, so the image needs no CORS and
  no other request.
-->
<template>
  <span
    class="set-badge"
    :data-size="size"
    :data-rarity="tint ?? undefined"
    aria-hidden="true"
  >
    <svg
      v-if="tint"
      class="set-badge-filter"
      width="0"
      height="0"
      focusable="false"
    >
      <filter
        :id="filterId"
        color-interpolation-filters="sRGB"
      >
        <feFlood class="set-badge-flood" />
        <feComposite
          in2="SourceAlpha"
          operator="in"
        />
      </filter>
    </svg>
    <img
      v-if="icon"
      :src="icon"
      alt=""
      loading="lazy"
      referrerpolicy="no-referrer"
      :style="tint ? { filter: `url(#${filterId})` } : undefined"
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

/* Not `display: none`, which stops some browsers from using the filter. */
.set-badge-filter {
  position: absolute;
  width: 0;
  height: 0;
  overflow: hidden;
}

.set-badge[data-rarity="uncommon"] .set-badge-flood {
  flood-color: var(--rarity-uncommon);
}

.set-badge[data-rarity="rare"] .set-badge-flood {
  flood-color: var(--rarity-rare);
}

.set-badge[data-rarity="mythic"] .set-badge-flood {
  flood-color: var(--rarity-mythic);
}
</style>
