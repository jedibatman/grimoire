<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink, type RouteLocationRaw } from 'vue-router'

import type { GlossaryExamples } from '@/api'
import { safeHttpsUrl } from '@/shared/cards/presentation'

import { catalogStateCopy, formatCount } from './presentation'

const props = defineProps<{
  examples: GlossaryExamples
  /** The mechanic's catalog keyword names; the browse link filters the catalog by every one. */
  catalogKeywords: readonly string[]
}>()

const unavailableText = computed(() =>
  props.examples.catalog_state === 'available' ? null : catalogStateCopy[props.examples.catalog_state],
)

/** The catalog list filtered by every catalog keyword name of the mechanic. */
const browseTo = computed<RouteLocationRaw>(() => ({ name: 'catalog', query: { 'keywords[]': [...props.catalogKeywords] } }))
const total = computed(() => props.examples.total ?? props.examples.cards.length)

function cardTo(id: string): RouteLocationRaw {
  return { name: 'catalog-card', params: { id } }
}
</script>

<template>
  <p
    v-if="unavailableText"
    class="catalog-state"
    data-testid="glossary-catalog-state"
  >
    {{ unavailableText }}
  </p>
  <p v-else-if="examples.cards.length === 0">
    No catalog card carries this keyword.
  </p>
  <template v-else>
    <ul class="example-cards">
      <li
        v-for="card in examples.cards"
        :key="card.id"
        class="example-card"
      >
        <img
          v-if="safeHttpsUrl(card.thumbnail_uri)"
          :src="safeHttpsUrl(card.thumbnail_uri) ?? undefined"
          :alt="card.name"
          width="488"
          height="680"
          loading="lazy"
          referrerpolicy="no-referrer"
        >
        <p
          v-else
          class="no-image"
        >
          No image
        </p>
        <RouterLink
          class="card-link"
          :to="cardTo(card.id)"
        >
          {{ card.name }}
        </RouterLink>
      </li>
    </ul>
    <RouterLink
      v-if="catalogKeywords.length > 0"
      class="text-link browse-link"
      :to="browseTo"
    >
      Browse all {{ formatCount(total) }} cards in the catalog
    </RouterLink>
  </template>
</template>

<style scoped>
.catalog-state {
  max-width: 60ch;
  color: var(--muted);
  overflow-wrap: anywhere;
}

.example-cards {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(min(100%, 9rem), 1fr));
  gap: 0.75rem;
  margin: 0;
  padding: 0;
  list-style: none;
}

/* Two columns at phone width. */
@media (max-width: 767px) {
  .example-cards {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}

.example-card {
  position: relative;
  display: grid;
  min-width: 0;
  align-content: start;
  gap: 0.4rem;
  padding: 0.5rem;
  border: 1px solid var(--border);
  border-radius: 0.6rem;
  background: var(--surface);
}

.example-card img {
  display: block;
  width: 100%;
  height: auto;
  border-radius: 0.4rem;
}

.no-image {
  display: grid;
  margin: 0;
  aspect-ratio: 488 / 680;
  place-items: center;
  border: 1px dashed var(--control-border);
  border-radius: 0.4rem;
  color: var(--muted);
}

.card-link {
  font-weight: 700;
  overflow-wrap: anywhere;
}

/* The whole card opens the detail, while the link's name stays the card name. */
.card-link::after {
  position: absolute;
  inset: 0;
  content: "";
}

.browse-link {
  display: inline-flex;
  min-height: 2.75rem;
  align-items: center;
  margin-top: 1rem;
  overflow-wrap: anywhere;
}
</style>
