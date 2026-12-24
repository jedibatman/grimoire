<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink, type RouteLocationRaw } from 'vue-router'

import type { ApiProblem } from '@/api'

const props = withDefaults(
  defineProps<{
    /** The classified problem; `null` means the request failed in transport (network, abort, parse). */
    problem: ApiProblem | null
    retrying?: boolean
    /** False where a retry makes no sense, such as a not-found card. */
    retryable?: boolean
    /** Heading level inside the page: views use 2, the add-print dialog 3. */
    level?: 2 | 3
    /** What a not-found names: the collection group, or the catalog print a form was opened for. */
    subject?: 'card' | 'print'
    /** False where a link away to the collection makes no sense, such as inside the add-print dialog. */
    backLink?: boolean
    /** Where Back To Collection goes. */
    backTo?: RouteLocationRaw
  }>(),
  { retrying: false, retryable: true, level: 2, subject: 'card', backLink: true, backTo: () => ({ name: 'collection' }) },
)

const emit = defineEmits<{ retry: [] }>()

interface ProblemCopy {
  heading: string
  body: string
  retryLabel: string | null
  backToCollection: boolean
}

const copy = computed<ProblemCopy>(() => {
  const problem = props.problem
  // Both collection states come from the database and are fixed by migrate.
  if (problem?.kind === 'collection-unavailable') {
    return problem.collectionState === 'absent'
      ? {
          heading: 'Collection Not Set Up',
          body:
            'The database has no collection shape record, so migrate has not set up the ' +
            'collection table here. Run migrate, or run pnpm reset --discard-data to start over ' +
            'with an empty database (it backs up the current data first), then check again.',
          retryLabel: 'Check Again',
          backToCollection: false,
        }
      : {
          heading: 'Collection Not Readable',
          body:
            'The server could not confirm that it may read the collection from its database. The ' +
            'collection or catalog shape record may name a different version than this build ' +
            'expects, or the database marker may not match this server. Run migrate, or run pnpm ' +
            'reset --discard-data to start over with an empty database (it backs up the current ' +
            'data first), then check again.',
          retryLabel: 'Check Again',
          backToCollection: false,
        }
  }
  if (problem?.kind === 'not-found' && props.subject === 'print') {
    return {
      heading: 'Print Not Found',
      body: 'That print is not in the catalog. It may have been removed when the catalog was refreshed.',
      retryLabel: null,
      backToCollection: true,
    }
  }
  if (problem?.kind === 'not-found') {
    return {
      heading: 'Card Not Found',
      body: 'That card is not in your collection. It may have been deleted.',
      retryLabel: null,
      backToCollection: true,
    }
  }
  if (problem?.kind === 'unauthenticated') {
    return {
      heading: 'Sign-In Required',
      body: 'Your session has ended. Sign in again to see your collection.',
      retryLabel: 'Check Again',
      backToCollection: false,
    }
  }
  return {
    heading: 'Collection Could Not Be Shown',
    body: 'Grimoire could not read your collection just now. Check your connection, then try again.',
    retryLabel: 'Try Again',
    backToCollection: false,
  }
})
</script>

<template>
  <section
    class="collection-problem"
    aria-labelledby="collection-problem-title"
    data-testid="collection-problem"
  >
    <component
      :is="`h${level}`"
      id="collection-problem-title"
    >
      {{ copy.heading }}
    </component>
    <p>{{ copy.body }}</p>
    <div class="collection-problem-actions">
      <button
        v-if="copy.retryLabel && retryable"
        type="button"
        class="button button-secondary"
        :aria-disabled="retrying ? 'true' : undefined"
        @click="retrying ? undefined : emit('retry')"
      >
        {{ copy.retryLabel }}
      </button>
      <RouterLink
        v-if="copy.backToCollection && backLink"
        class="text-link"
        :to="backTo"
      >
        Back To Collection
      </RouterLink>
    </div>
  </section>
</template>

<style scoped>
.collection-problem {
  margin-top: var(--space-xxl);
  padding: var(--pad-overlay);
  border: 1px solid var(--border);
  border-left: var(--stripe-width) solid var(--accent);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.collection-problem p {
  color: var(--muted);
  line-height: var(--leading-body);
  overflow-wrap: anywhere;
}

.collection-problem-actions {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-lg);
}
</style>
