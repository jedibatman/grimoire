<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink } from 'vue-router'

import type { ApiProblem } from '@/api'

import { unavailableCopy } from './presentation'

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
  switch (problem?.kind) {
    case 'not-found':
      return {
        heading: 'Deck Not Found',
        body: 'That deck is not one of your decks. It may have been deleted.',
        retryLabel: null,
        backToDecks: true,
      }
    case 'playtest-unavailable':
      return { ...unavailableCopy(problem.playtestState), retryLabel: 'Check Again', backToDecks: false }
    case 'decks-unavailable':
      return {
        heading: 'Decks Unavailable',
        body:
          problem.decksState === 'absent'
            ? 'The database has no deck shape record, so migrate has not set up the deck tables here. Run migrate, then check again.'
            : 'The server could not confirm that it may read decks from its database. Run migrate, then check again.',
        retryLabel: 'Check Again',
        backToDecks: false,
      }
    case 'unauthenticated':
      return {
        heading: 'Sign-In Required',
        body: 'Your session has ended. Sign in again to playtest your decks.',
        retryLabel: 'Check Again',
        backToDecks: false,
      }
    default:
      return {
        heading: 'Playtest Could Not Be Shown',
        body: 'Grimoire could not reach the playtester just now. Check your connection, then try again.',
        retryLabel: 'Try Again',
        backToDecks: false,
      }
  }
})
</script>

<template>
  <section
    class="playtest-problem"
    aria-labelledby="playtest-problem-title"
    data-testid="playtest-problem"
  >
    <h2
      id="playtest-problem-title"
      tabindex="-1"
    >
      {{ copy.heading }}
    </h2>
    <p>{{ copy.body }}</p>
    <div class="playtest-problem-actions">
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
        to="/decks"
      >
        Back To Decks
      </RouterLink>
    </div>
  </section>
</template>

<style scoped>
.playtest-problem {
  margin-top: var(--space-xxl);
  padding: var(--pad-overlay);
  border: 1px solid var(--border);
  border-left: var(--stripe-width) solid var(--accent);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.playtest-problem p {
  color: var(--muted);
  line-height: var(--leading-body);
  overflow-wrap: anywhere;
}

.playtest-problem-actions {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-lg);
}
</style>
