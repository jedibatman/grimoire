<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink } from 'vue-router'

import type { ApiProblem } from '@/api'

const props = withDefaults(
  defineProps<{
    /** The classified problem; `null` means the request failed in transport (network, abort, parse). */
    problem: ApiProblem | null
    retrying?: boolean
  }>(),
  { retrying: false },
)

const emit = defineEmits<{ retry: [] }>()

interface ProblemCopy {
  heading: string
  body: string
  retryLabel: string | null
  backToDecks: boolean
}

const copy = computed<ProblemCopy>(() => {
  const problem = props.problem
  // Both states come from the database and are fixed by migrate.
  if (problem?.kind === 'decks-unavailable') {
    return problem.decksState === 'absent'
      ? {
          heading: 'Decks Not Set Up',
          body:
            'The database has no deck shape record, so migrate has not set up the deck tables here. ' +
            'Run migrate, then check again.',
          retryLabel: 'Check Again',
          backToDecks: false,
        }
      : {
          heading: 'Decks Not Readable',
          body:
            'The server could not confirm that it may read decks from its database. The deck or ' +
            'catalog shape record may name a different version than this build expects. Run ' +
            'migrate, then check again.',
          retryLabel: 'Check Again',
          backToDecks: false,
        }
  }
  if (problem?.kind === 'not-found') {
    return {
      heading: 'Deck Not Found',
      body: 'That deck is not one of your decks. It may have been deleted.',
      retryLabel: null,
      backToDecks: true,
    }
  }
  if (problem?.kind === 'unauthenticated') {
    return {
      heading: 'Sign-In Required',
      body: 'Your session has ended. Sign in again to see your decks.',
      retryLabel: 'Check Again',
      backToDecks: false,
    }
  }
  return {
    heading: 'Decks Could Not Be Shown',
    body: 'Grimoire could not read your decks just now. Check your connection, then try again.',
    retryLabel: 'Try Again',
    backToDecks: false,
  }
})
</script>

<template>
  <section
    class="deck-problem"
    aria-labelledby="deck-problem-title"
    data-testid="deck-problem"
  >
    <h2
      id="deck-problem-title"
      tabindex="-1"
    >
      {{ copy.heading }}
    </h2>
    <p>{{ copy.body }}</p>
    <div class="deck-problem-actions">
      <button
        v-if="copy.retryLabel"
        type="button"
        class="button button-secondary"
        :aria-disabled="retrying ? 'true' : undefined"
        @click="retrying ? undefined : emit('retry')"
      >
        {{ copy.retryLabel }}
      </button>
      <RouterLink
        v-if="copy.backToDecks"
        class="text-link"
        :to="{ name: 'decks' }"
      >
        Back To Decks
      </RouterLink>
    </div>
  </section>
</template>

<style scoped>
.deck-problem {
  margin-top: var(--space-xxl);
  padding: var(--pad-overlay);
  border: 1px solid var(--border);
  border-left: var(--stripe-width) solid var(--accent);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.deck-problem p {
  color: var(--muted);
  line-height: var(--leading-body);
  overflow-wrap: anywhere;
}

.deck-problem-actions {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-lg);
}
</style>
