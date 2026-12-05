<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'

import type { ApiProblem } from '@/api'
import { returnUrlQuery } from '@/shared/returnNavigation'

const props = withDefaults(
  defineProps<{
    /** The classified problem; `null` means the request failed in transport (network, abort, parse). */
    problem: ApiProblem | null
    retrying: boolean
    /** What the route reads, for the not-found copy. */
    subject?: 'card' | 'print'
  }>(),
  { subject: 'card' },
)

const emit = defineEmits<{ retry: [] }>()

interface ProblemCopy {
  heading: string
  body: string
  retryLabel: string | null
  startOver: boolean
  signIn?: boolean
}

const route = useRoute()
const router = useRouter()
// Signing in brings the user back to this catalog page.
const signInQuery = computed(() => ({
  ...returnUrlQuery(router, route.fullPath),
  reason: 'session-expired',
}))

const copy = computed<ProblemCopy>(() => {
  const problem = props.problem

  // Every catalog state comes from the database. `absent` and `incompatible` are fixed
  // by migrate; only `not_ready` is fixed by importing the catalog.
  if (problem?.kind === 'unavailable') {
    switch (problem.catalogState) {
      case 'absent':
        return {
          heading: 'Catalog Not Set Up',
          body:
            'The database has no catalog shape record, so migrate has not set up the catalog ' +
            'tables here. Run migrate, or run pnpm reset --discard-data to start over with an ' +
            'empty database (it backs up the current data first), then check again.',
          retryLabel: 'Check Again',
          startOver: false,
        }
      case 'incompatible':
        return problem.catalogReason === 'catalog_shape_incompatible'
          ? {
              heading: 'Catalog Shape Out Of Date',
              body:
                'The catalog shape record in the database names a different catalog version ' +
                'than this build expects. Run migrate to bring the catalog tables up to date, or ' +
                'run pnpm reset --discard-data to start over with an empty database (it backs up ' +
                'the current data first), then check again.',
              retryLabel: 'Check Again',
              startOver: false,
            }
          : {
              heading: 'Catalog Not Readable',
              body:
                'The server could not confirm that it may read the catalog from its database. ' +
                'The database marker may not match this server, the web role may lack a catalog ' +
                'privilege, or the database may not have answered. Run migrate, which restores ' +
                'the catalog grants, or run pnpm reset --discard-data to start over with an empty ' +
                'database (it backs up the current data first), then check again.',
              retryLabel: 'Check Again',
              startOver: false,
            }
      case 'not_ready':
        return {
          heading: 'Catalog Not Imported Yet',
          body:
            'The catalog tables are set up, but no completed card import is recorded yet. Run ' +
            'pnpm catalog:bootstrap to import the committed card seed, then check again.',
          retryLabel: 'Check Again',
          startOver: false,
        }
    }
  }

  switch (problem?.kind) {
    case 'not-found':
      return {
        heading: props.subject === 'print' ? 'Print Not Found' : 'Card Not Found',
        body: `No catalog ${props.subject} has this identifier. The link may be wrong or out of date.`,
        retryLabel: null,
        startOver: true,
      }
    case 'validation':
      return {
        heading: 'Search Not Accepted',
        body:
          Object.values(problem.errors).flat().join(' ') ||
          'The search in this address is not valid.',
        retryLabel: null,
        startOver: true,
      }
    case 'unauthenticated':
      return {
        heading: 'Sign In Required',
        body: 'Your session has ended, or this browser is not signed in. Sign in to keep browsing the catalog.',
        retryLabel: null,
        startOver: false,
        signIn: true,
      }
    case 'network':
      return {
        heading: 'Server Unreachable',
        body:
          'The request did not reach the server. Check that it is running and that this ' +
          'page is served from it, then retry.',
        retryLabel: 'Retry',
        startOver: false,
      }
    default:
      return {
        heading: 'Catalog Request Failed',
        body: 'The catalog could not be loaded. This is usually temporary.',
        retryLabel: 'Retry',
        startOver: false,
      }
  }
})
</script>

<template>
  <section
    class="problem-panel"
    aria-labelledby="catalog-problem-title"
  >
    <h2 id="catalog-problem-title">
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
        v-if="copy.startOver"
        class="text-link"
        :to="{ name: 'catalog' }"
      >
        Return To Catalog
      </RouterLink>
      <RouterLink
        v-if="copy.signIn"
        class="button"
        :to="{ name: 'log-in', query: signInQuery }"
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

.problem-panel h2 {
  margin: 0;
}

.problem-panel p {
  max-width: var(--measure);
  color: var(--muted);
  line-height: var(--leading-body);
}

.trace-id code {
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
