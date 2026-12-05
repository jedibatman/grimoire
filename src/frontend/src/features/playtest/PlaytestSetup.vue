<script setup lang="ts">
import { computed, useTemplateRef, watch } from 'vue'
import { RouterLink } from 'vue-router'

import type { ApiOutcome, ApiProblem, PlaytestReadiness, PlaytestSetup } from '@/api'
import { announce } from '@/shared/announcer'

import PlaytestReadinessPanel from './PlaytestReadinessPanel.vue'
import {
  catalogUnavailableMessage,
  commanderOnlyMessage,
  decksUnavailableMessage,
  opponentSeats,
  readinessFailedMessage,
  readinessSummary,
  seatName,
  unavailableCopy,
} from './presentation'

const props = defineProps<{
  setup: PlaytestSetup
  /** The selected opponents, in seat order. */
  selection: readonly string[]
  /** Readiness was asked for this selection. */
  checked: boolean
  readiness: ApiOutcome<PlaytestReadiness> | null
  checking: boolean
  readinessFailed: boolean
  pending: boolean
  notice: { text: string; tone: 'info' | 'error' } | null
}>()

const emit = defineEmits<{
  'update:selection': [selection: string[]]
  check: []
  start: []
}>()

const headingElement = useTemplateRef<HTMLElement>('heading')

defineExpose({
  focusHeading(): void {
    headingElement.value?.focus()
  },
  /** Focuses the readiness report's heading, or the setup heading when there is no report. */
  focusReadiness(): void {
    const readinessHeading = document.getElementById('playtest-readiness-title')
    if (readinessHeading) {
      readinessHeading.focus()
    } else {
      headingElement.value?.focus()
    }
  },
})

const full = computed(() => props.selection.length >= opponentSeats)

function toggle(deckId: string, checked: boolean): void {
  const without = props.selection.filter((selected) => selected !== deckId)
  emit('update:selection', checked && without.length < opponentSeats ? [...without, deckId] : without)
}

const seats = computed(() =>
  props.selection.map((deckId, index) => ({
    seat: seatName(`p${String(index + 2)}`),
    name: props.setup.opponentCandidates.find((candidate) => candidate.id === deckId)?.name ?? 'A deck that is no longer available',
  })),
)

const report = computed(() => (props.readiness?.ok ? props.readiness.data : null))

function readinessProblemText(problem: ApiProblem): string {
  switch (problem.kind) {
    case 'validation':
      return problem.errors['opponentDeckIds']?.[0] ?? readinessFailedMessage
    case 'unavailable':
      return catalogUnavailableMessage
    case 'decks-unavailable':
      return decksUnavailableMessage
    case 'playtest-unavailable':
      return unavailableCopy(problem.playtestState).body
    case 'not-found':
      return 'This deck is no longer available.'
    default:
      return readinessFailedMessage
  }
}

const readinessProblem = computed(() => {
  if (props.readinessFailed) {
    return readinessFailedMessage
  }
  const outcome = props.readiness
  return outcome && !outcome.ok ? readinessProblemText(outcome.problem) : null
})

// A finished check is announced politely: the verdict, or why it could not be checked.
watch(
  () => props.checking,
  (checking, wasChecking) => {
    if (checking || !wasChecking || !props.checked) {
      return
    }
    const text = readinessProblem.value ?? (report.value ? readinessSummary(report.value) : null)
    if (text !== null) {
      void announce(text)
    }
  },
)

const canCheck = computed(() => props.selection.length === opponentSeats && !props.pending)
const canStart = computed(() => report.value?.ready === true && props.selection.length === opponentSeats)
</script>

<template>
  <section
    class="playtest-setup"
    aria-labelledby="playtest-setup-title"
  >
    <h2
      id="playtest-setup-title"
      ref="heading"
      tabindex="-1"
    >
      Set Up The Table
    </h2>

    <p
      v-if="notice"
      class="notice"
      :class="{ 'notice-error': notice.tone === 'error' }"
      data-testid="playtest-setup-notice"
    >
      {{ notice.text }}
    </p>

    <p
      v-if="!setup.supported"
      class="notice"
      data-testid="playtest-commander-only"
    >
      {{ commanderOnlyMessage }}
      This deck uses the {{ setup.deck.format }} format.
    </p>

    <template v-else>
      <p class="setup-intro">
        You play seat p1 with {{ setup.deck.name }}. Choose three of your other Commander decks for the AI seats p2 to p4,
        check readiness, then start.
      </p>

      <p
        v-if="setup.opponentCandidates.length < opponentSeats"
        class="notice"
      >
        A table needs three other Commander decks as opponents, and you have {{ setup.opponentCandidates.length }}.
        <RouterLink
          class="text-link"
          to="/decks/new"
        >
          Create a deck
        </RouterLink>
      </p>

      <fieldset
        class="opponent-picker"
        aria-describedby="playtest-opponent-count"
      >
        <legend>Opponents</legend>
        <p
          id="playtest-opponent-count"
          class="field-hint"
        >
          {{ selection.length }} / {{ opponentSeats }} opponents selected. Seats follow the order you choose them.
        </p>
        <ul class="opponent-list">
          <li
            v-for="candidate in setup.opponentCandidates"
            :key="candidate.id"
          >
            <label class="opponent-choice">
              <input
                type="checkbox"
                :checked="selection.includes(candidate.id)"
                :disabled="pending || (full && !selection.includes(candidate.id))"
                @change="toggle(candidate.id, ($event.target as HTMLInputElement).checked)"
              >
              <span>{{ candidate.name }}</span>
            </label>
          </li>
        </ul>
        <ol
          v-if="seats.length > 0"
          class="seat-list"
          aria-label="Selected seats"
        >
          <li
            v-for="seat in seats"
            :key="seat.seat"
          >
            {{ seat.seat }}: {{ seat.name }}
          </li>
        </ol>
      </fieldset>

      <div class="setup-actions">
        <button
          type="button"
          class="button button-secondary"
          :disabled="!canCheck"
          :aria-disabled="checking ? 'true' : undefined"
          @click="checking ? undefined : emit('check')"
        >
          Check Readiness
        </button>
        <button
          type="button"
          class="button"
          :disabled="!canStart"
          :aria-disabled="pending ? 'true' : undefined"
          @click="pending ? undefined : emit('start')"
        >
          Start Playtest
        </button>
      </div>

      <p
        v-if="checked && checking && !report"
        class="field-hint"
      >
        Checking readiness…
      </p>
      <p
        v-else-if="readinessProblem"
        class="notice notice-error"
        data-testid="playtest-readiness-problem"
      >
        {{ readinessProblem }}
      </p>
      <PlaytestReadinessPanel
        v-else-if="report"
        :readiness="report"
      />
    </template>
  </section>
</template>

<style scoped>
.playtest-setup {
  margin-top: var(--space-xxl);
}

.setup-intro {
  max-width: 62ch;
  line-height: var(--leading-body);
}

.opponent-picker {
  margin: var(--space-xxl) 0 0;
  padding: var(--space-lg);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  min-width: 0;
}

.opponent-picker legend {
  padding: 0 var(--space-xs);
  font-weight: var(--weight-strong);
}

.opponent-list,
.seat-list {
  display: grid;
  gap: var(--space-sm);
  margin: var(--space-md) 0 0;
  padding: 0;
}

.opponent-list {
  list-style: none;
}

.seat-list {
  padding-inline-start: var(--space-xl);
}

.opponent-choice {
  display: flex;
  align-items: center;
  gap: var(--space-sm);
  min-height: var(--control-height);
  overflow-wrap: anywhere;
}

.opponent-choice input {
  flex: none;
  width: 1.25rem;
  height: 1.25rem;
}

.setup-actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-md);
  margin-top: var(--space-xl);
}
</style>
