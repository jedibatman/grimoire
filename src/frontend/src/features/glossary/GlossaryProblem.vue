<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink, useRoute, useRouter, type RouteLocationRaw } from 'vue-router'

import type { ApiProblem, GlossaryRulesState } from '@/api'
import { returnUrlQuery } from '@/shared/returnNavigation'

import { rulesStateCopy } from './presentation'

const props = defineProps<{
  /** A rules state other than `available`, from a list body or a mechanic-not-found Problem. */
  rulesState?: GlossaryRulesState | null
  /** The classified problem; `null` with no rules state means the request failed in transport. */
  problem?: ApiProblem | null
  retrying: boolean
  /**
   * The detail's way back to the list, keeping the list's search. Without it (on the list
   * itself) the panel offers Clear Search instead.
   */
  backTo?: RouteLocationRaw
}>()

const emit = defineEmits<{ retry: [] }>()

interface Copy {
  heading: string
  body: string
  retryLabel: string | null
  /** Whether the panel links back to the list (on the detail) or clears the search (on the list). */
  listLink: boolean
  signIn: boolean
}

const route = useRoute()
const router = useRouter()
const signInTo = computed<RouteLocationRaw>(() => ({
  name: 'log-in',
  query: { ...returnUrlQuery(router, route.fullPath), reason: 'session-expired' },
}))

const listLink = computed(() =>
  props.backTo === undefined
    ? { to: { name: 'glossary' } satisfies RouteLocationRaw, label: 'Clear Search' }
    : { to: props.backTo, label: 'Back To The Glossary' },
)

const copy = computed<Copy>(() => {
  const state = props.rulesState
  if (state !== undefined && state !== null && state !== 'available') {
    return { ...rulesStateCopy[state], retryLabel: 'Check Again', listLink: false, signIn: false }
  }
  const problem = props.problem ?? null
  switch (problem?.kind) {
    case 'mechanic-not-found':
    case 'not-found':
      return {
        heading: 'Mechanic Not Found',
        body: 'The loaded rules edition has no mechanic with this identifier. The link may be wrong or out of date.',
        retryLabel: null,
        listLink: true,
        signIn: false,
      }
    case 'validation':
      return {
        heading: 'Search Not Accepted',
        body: Object.values(problem.errors).flat().join(' ') || 'The search in this address is not valid.',
        retryLabel: null,
        listLink: true,
        signIn: false,
      }
    case 'unauthenticated':
      return {
        heading: 'Sign In Required',
        body: 'Your session has ended, or this browser is not signed in. Sign in to keep reading the glossary.',
        retryLabel: null,
        listLink: false,
        signIn: true,
      }
    case 'network':
      return {
        heading: 'Server Unreachable',
        body: 'The request did not reach the server. Check that it is running and that this page is served from it, then retry.',
        retryLabel: 'Retry',
        listLink: false,
        signIn: false,
      }
    default:
      return {
        heading: 'Glossary Could Not Be Shown',
        body: 'The glossary could not be loaded. This is usually temporary.',
        retryLabel: 'Retry',
        listLink: false,
        signIn: false,
      }
  }
})
</script>

<template>
  <section
    class="problem-panel"
    aria-labelledby="glossary-problem-title"
    data-testid="glossary-problem"
  >
    <h2
      id="glossary-problem-title"
      class="problem-title"
    >
      {{ copy.heading }}
    </h2>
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
        v-if="copy.listLink"
        class="text-link"
        :to="listLink.to"
      >
        {{ listLink.label }}
      </RouterLink>
      <RouterLink
        v-if="copy.signIn"
        class="button"
        :to="signInTo"
      >
        Sign In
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
