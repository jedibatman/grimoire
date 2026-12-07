<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink, type RouteLocationRaw } from 'vue-router'

import type { ApiProblem } from '@/api'

import CatalogProblem from '../CatalogProblem.vue'
import { unavailableCopy } from './presentation'

const props = defineProps<{
  /** The classified problem; `null` means the request failed in transport. */
  problem: ApiProblem | null
  retrying: boolean
  /** Where the invalid-filter state's link goes: the format page with no filter. */
  clearFilterTo?: RouteLocationRaw
  /** The heading level; 3 when the panel sits inside a section that has its own h2. */
  headingLevel?: 2 | 3
}>()

const emit = defineEmits<{ retry: [] }>()

interface Copy {
  heading: string
  body: string
  retryLabel: string | null
  link: { to: RouteLocationRaw; label: string } | null
}

/** The catalog's own states and sign-in keep the catalog's panel; the rest have rules support copy. */
const catalogPanel = computed(() => {
  const kind = props.problem?.kind
  return kind === 'unavailable' || kind === 'unauthenticated' || kind === 'network'
})

const overviewTo: RouteLocationRaw = { name: 'rules-support' }

const copy = computed<Copy>(() => {
  const problem = props.problem
  switch (problem?.kind) {
    case 'rules-support-unavailable': {
      const text = unavailableCopy(problem.reason)
      return { heading: text.heading, body: text.body, retryLabel: text.retry ? 'Try Again' : null, link: null }
    }
    case 'catalog-format-not-found':
      return {
        heading: 'Format Not Found',
        body: 'Engine coverage has no format with this name. The link may be wrong or out of date.',
        retryLabel: null,
        link: { to: overviewTo, label: 'All Formats' },
      }
    case 'validation':
      return {
        heading: 'Filter Not Accepted',
        body:
          'The status or blocker in this address is not one the card list accepts. A blocker filters ' +
          'only the not-supported cards.',
        retryLabel: null,
        link: props.clearFilterTo ? { to: props.clearFilterTo, label: 'Clear The Filter' } : { to: overviewTo, label: 'All Formats' },
      }
    default:
      return {
        heading: 'Engine Coverage Request Failed',
        body: 'Engine coverage could not be loaded. This is usually temporary.',
        retryLabel: 'Retry',
        link: null,
      }
  }
})
</script>

<template>
  <CatalogProblem
    v-if="catalogPanel"
    :problem="problem"
    :retrying="retrying"
    @retry="emit('retry')"
  />
  <section
    v-else
    class="problem-panel"
    aria-labelledby="rules-support-problem-title"
  >
    <component
      :is="headingLevel === 3 ? 'h3' : 'h2'"
      id="rules-support-problem-title"
      class="problem-title"
    >
      {{ copy.heading }}
    </component>
    <p>{{ copy.body }}</p>
    <p
      v-if="problem?.traceId"
      class="trace-id"
    >
      Trace ID: <code>{{ problem.traceId }}</code>
    </p>
    <div class="problem-actions">
      <button
        v-if="copy.retryLabel"
        type="button"
        class="button"
        :aria-busy="retrying"
        @click="emit('retry')"
      >
        {{ retrying ? 'Checking…' : copy.retryLabel }}
      </button>
      <RouterLink
        v-if="copy.link"
        class="text-link"
        :to="copy.link.to"
      >
        {{ copy.link.label }}
      </RouterLink>
    </div>
  </section>
</template>

<style scoped>
.problem-panel {
  margin-top: var(--space-xxl);
  padding: var(--pad-overlay);
  border: 1px solid var(--border);
  border-left: var(--stripe-width) solid var(--accent);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.problem-title {
  margin: 0;
}

.problem-panel p {
  max-width: var(--measure);
  color: var(--muted);
  line-height: var(--leading-body);
  overflow-wrap: anywhere;
}

.problem-actions {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-lg);
}

.problem-actions .text-link {
  margin-top: 0;
}
</style>
