<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, useTemplateRef, watchEffect } from 'vue'
import { RouterLink, useRoute, useRouter, type RouteLocationRaw } from 'vue-router'

import { useFocusRecovery } from '@/shared/focusRecovery'

import CatalogProblem from './CatalogProblem.vue'
import ProbeNote from './ProbeNote.vue'
import { catalogCardQuery } from './queries'
import { parseCatalogQuery, toCatalogQuery } from './urlState'

const route = useRoute()
const router = useRouter()
const cardId = computed(() => String(route.params['id'] ?? ''))

const { data, isError, isFetching, isPending, refetch } = useQuery(() =>
  catalogCardQuery(cardId.value),
)

const problem = computed(() => (data.value && !data.value.ok ? data.value.problem : null))
const card = computed(() => (data.value?.ok ? data.value.data : null))
const showProblem = computed(() => isError.value || problem.value !== null)

// Only follow absolute https references from catalog data; anything else is not rendered as a link.
const referenceHref = computed(() => {
  const raw = card.value?.featuredPrint?.scryfallUri
  if (!raw) {
    return null
  }
  try {
    return new URL(raw).protocol === 'https:' ? raw : null
  } catch {
    return null
  }
})

const statusText = computed(() => {
  if (isPending.value) {
    return 'Loading card…'
  }
  if (showProblem.value) {
    return isFetching.value ? 'Checking the catalog again…' : 'The card could not be shown.'
  }
  return card.value ? `Showing ${card.value.name}.` : ''
})

watchEffect(() => {
  if (card.value) {
    document.title = `${card.value.name} · Grimoire`
  }
})

// Return to the list the user came from. The router records the previous location in history state;
// only its canonical q/page survive, so nothing else reaches the URL.
const backTo = computed<RouteLocationRaw>(() => {
  void route.fullPath
  const back: unknown = router.options.history.state['back']
  if (typeof back === 'string') {
    const previous = router.resolve(back)
    if (previous.name === 'catalog') {
      return { name: 'catalog', query: toCatalogQuery(parseCatalogQuery(previous.query)) }
    }
  }
  return { name: 'catalog' }
})

const pageRoot = useTemplateRef<HTMLElement>('page-root')
const cardTitle = useTemplateRef<HTMLElement>('card-title')

// A successful retry replaces the problem panel that held focus; move focus to the card heading.
useFocusRecovery(() => [isPending.value, showProblem.value, card.value], pageRoot, cardTitle)

function retry() {
  void refetch()
}
</script>

<template>
  <article
    ref="page-root"
    class="catalog-page"
    aria-labelledby="card-title"
  >
    <header class="catalog-header">
      <p class="eyebrow">
        Bootstrap Probe
      </p>
      <h1
        id="card-title"
        ref="card-title"
        class="catalog-title"
        tabindex="-1"
      >
        {{ card?.name ?? 'Card Detail' }}
      </h1>
      <ProbeNote />
      <RouterLink
        class="text-link"
        :to="backTo"
      >
        Back To Catalog
      </RouterLink>
    </header>

    <p
      class="catalog-status"
      role="status"
      aria-live="polite"
    >
      {{ statusText }}
    </p>

    <CatalogProblem
      v-if="!isPending && showProblem"
      :problem="isError ? null : problem"
      :retrying="isFetching"
      @retry="retry"
    />

    <template v-else-if="card">
      <section aria-labelledby="card-faces-title">
        <h2 id="card-faces-title">
          Faces
        </h2>
        <ul
          v-if="card.faceNames.length > 0"
          class="face-list"
        >
          <li
            v-for="(face, index) in card.faceNames"
            :key="`${index}-${face}`"
          >
            {{ face }}
          </li>
        </ul>
        <p v-else>
          No face names are recorded for this card.
        </p>
      </section>

      <section aria-labelledby="card-print-title">
        <h2 id="card-print-title">
          Featured Print
        </h2>
        <div
          v-if="card.featuredPrint"
          class="print-layout"
        >
          <dl class="status-card print-facts">
            <div>
              <dt>Set</dt>
              <dd>
                {{ card.featuredPrint.setName }} ({{ card.featuredPrint.setCode.toUpperCase() }})
              </dd>
            </div>
            <div>
              <dt>Collector Number</dt>
              <dd>{{ card.featuredPrint.collectorNumber }}</dd>
            </div>
            <div>
              <dt>Released</dt>
              <dd>
                <time
                  v-if="card.featuredPrint.releasedAt"
                  :datetime="card.featuredPrint.releasedAt"
                >{{ card.featuredPrint.releasedAt }}</time>
                <template v-else>
                  Unknown
                </template>
              </dd>
            </div>
            <div v-if="referenceHref">
              <dt>Reference</dt>
              <dd>
                <a
                  :href="referenceHref"
                  rel="external noreferrer"
                >View On Scryfall</a>
              </dd>
            </div>
          </dl>
          <img
            v-if="card.featuredPrint.imageUri"
            class="print-image"
            :src="card.featuredPrint.imageUri"
            :alt="`${card.name}, ${card.featuredPrint.setName} printing`"
            width="488"
            height="680"
            loading="lazy"
            referrerpolicy="no-referrer"
          >
        </div>
        <p v-else>
          No featured print is recorded for this card.
        </p>
      </section>
    </template>
  </article>
</template>

<style scoped>
section {
  margin-top: 2rem;
}

.face-list {
  margin: 0.75rem 0 0;
  padding-left: 1.25rem;
  line-height: 1.6;
  overflow-wrap: anywhere;
}

.print-layout {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 1.5rem;
  align-items: start;
}

.print-facts {
  margin-top: 0.75rem;
}

.print-facts dd {
  overflow-wrap: anywhere;
}

.print-image {
  width: 100%;
  max-width: 18rem;
  height: auto;
  border-radius: 0.75rem;
}

@media (min-width: 48rem) {
  .print-layout {
    grid-template-columns: minmax(0, 1fr) 18rem;
  }
}
</style>
