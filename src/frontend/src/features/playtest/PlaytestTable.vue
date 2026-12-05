<script setup lang="ts">
import { computed, useTemplateRef } from 'vue'

import type { PlaytestChoices, PlaytestLegalAction, PlaytestObject, PlaytestSession } from '@/api'

import PlaytestActions from './PlaytestActions.vue'
import { canContinue, logLine, phaseLabel, playerLabel, plural, seatName } from './presentation'

const props = defineProps<{
  session: PlaytestSession
  pending: boolean
  notice: { text: string; tone: 'info' | 'error' } | null
}>()

const emit = defineEmits<{
  act: [action: PlaytestLegalAction, choices: PlaytestChoices]
  advance: []
}>()

const tableHeading = useTemplateRef<HTMLElement>('table-heading')
const actionsHeading = useTemplateRef<HTMLElement>('actions-heading')

defineExpose({
  focus(target: 'table' | 'actions'): void {
    ;(target === 'table' ? tableHeading.value : actionsHeading.value)?.focus()
  },
})

const human = computed(() => props.session.players.find((player) => player.playerId === 'p1') ?? null)
const opponents = computed(() => props.session.players.filter((player) => player.playerId !== 'p1'))
const showContinue = computed(() => canContinue(props.session))

function cardText(card: PlaytestObject): string {
  const name = card.name ?? 'Unknown card'
  return card.tapped ? `${name} (tapped)` : name
}

/** A permanent's line: its name, its stats when it is a creature, and whether it is tapped. */
function permanentText(permanent: PlaytestSession['players'][number]['battlefield'][number]): string {
  const stats = permanent.power !== null && permanent.toughness !== null ? ` ${String(permanent.power)}/${String(permanent.toughness)}` : ''
  return `${cardText(permanent.card)}${stats}`
}

const priority = computed(() => {
  const table = props.session.table
  const parts = [
    table.activePlayerId ? `Active: ${seatName(table.activePlayerId)}` : null,
    table.priorityPlayerId ? `Priority: ${seatName(table.priorityPlayerId)}` : null,
  ]
  return parts.filter((part): part is string => part !== null).join(' · ')
})

const finished = computed(() => props.session.status === 'finished')
</script>

<template>
  <section
    class="playtest-table"
    aria-labelledby="playtest-table-title"
    data-testid="playtest-table"
  >
    <div class="table-summary">
      <h2
        id="playtest-table-title"
        ref="table-heading"
        tabindex="-1"
      >
        Table
      </h2>
      <p data-testid="playtest-phase">
        {{ phaseLabel(session) }}
      </p>
      <p
        v-if="priority"
        class="field-hint"
      >
        {{ priority }}
      </p>
      <p
        v-if="finished"
        class="notice"
      >
        The game is over.
      </p>
    </div>

    <section
      class="table-block"
      aria-labelledby="playtest-actions-title"
    >
      <h3
        id="playtest-actions-title"
        ref="actions-heading"
        tabindex="-1"
      >
        Your Actions
      </h3>
      <p
        v-if="notice"
        class="notice"
        :class="{ 'notice-error': notice.tone === 'error' }"
        data-testid="playtest-table-notice"
      >
        {{ notice.text }}
      </p>
      <p
        v-if="pending"
        class="field-hint"
      >
        Sending your action…
      </p>
      <button
        v-if="showContinue"
        type="button"
        class="button continue-button"
        :aria-disabled="pending ? 'true' : undefined"
        @click="pending ? undefined : emit('advance')"
      >
        Continue
      </button>
      <PlaytestActions
        :session="session"
        :pending="pending"
        @act="(action, choices) => emit('act', action, choices)"
      />
    </section>

    <section
      v-if="human"
      class="table-block"
      aria-labelledby="playtest-seat-p1"
      data-testid="playtest-human"
    >
      <h3 id="playtest-seat-p1">
        Your Seat
      </h3>
      <p class="field-hint">
        {{ playerLabel(human) }} · Life {{ human.life }} · Library {{ plural(human.libraryCount, 'card', 'cards') }}
      </p>
      <div class="zones">
        <section aria-labelledby="playtest-p1-hand">
          <h4 id="playtest-p1-hand">
            Hand ({{ human.handCount }})
          </h4>
          <p
            v-if="(human.hand ?? []).length === 0"
            class="field-hint"
          >
            Empty
          </p>
          <ul
            v-else
            class="zone-list"
          >
            <li
              v-for="card in human.hand ?? []"
              :key="card.id"
            >
              {{ cardText(card) }}
            </li>
          </ul>
        </section>
        <section aria-labelledby="playtest-p1-battlefield">
          <h4 id="playtest-p1-battlefield">
            Battlefield
          </h4>
          <p
            v-if="(human.battlefield).length === 0"
            class="field-hint"
          >
            Empty
          </p>
          <ul
            v-else
            class="zone-list"
          >
            <li
              v-for="permanent in human.battlefield"
              :key="permanent.card.id"
            >
              {{ permanentText(permanent) }}
            </li>
          </ul>
        </section>
        <section aria-labelledby="playtest-p1-command">
          <h4 id="playtest-p1-command">
            Command zone
          </h4>
          <p
            v-if="(human.command).length === 0"
            class="field-hint"
          >
            Empty
          </p>
          <ul
            v-else
            class="zone-list"
          >
            <li
              v-for="card in human.command"
              :key="card.id"
            >
              {{ cardText(card) }}
            </li>
          </ul>
        </section>
        <section aria-labelledby="playtest-p1-graveyard">
          <h4 id="playtest-p1-graveyard">
            Graveyard and exile
          </h4>
          <p
            v-if="([...human.graveyard, ...human.exile]).length === 0"
            class="field-hint"
          >
            Empty
          </p>
          <ul
            v-else
            class="zone-list"
          >
            <li
              v-for="card in [...human.graveyard, ...human.exile]"
              :key="card.id"
            >
              {{ cardText(card) }} ({{ card.zone }})
            </li>
          </ul>
        </section>
      </div>
    </section>

    <section
      class="table-block"
      aria-labelledby="playtest-opponents-title"
      data-testid="playtest-opponents"
    >
      <h3 id="playtest-opponents-title">
        Opponents
      </h3>
      <div class="opponents">
        <section
          v-for="player in opponents"
          :key="player.playerId"
          class="opponent"
          :aria-labelledby="`playtest-seat-${player.playerId}`"
        >
          <h4 :id="`playtest-seat-${player.playerId}`">
            {{ playerLabel(player) }}
          </h4>
          <p class="field-hint">
            Life {{ player.life }}{{ player.hasLost ? ' · Lost' : '' }} · Hand {{ player.handCount }} hidden · Library
            {{ player.libraryCount }}
          </p>
          <p
            v-if="player.command.length > 0"
          >
            Command zone: {{ player.command.map(cardText).join(', ') }}
          </p>
          <p v-if="player.battlefield.length > 0">
            Battlefield: {{ player.battlefield.map(permanentText).join(', ') }}
          </p>
          <p v-if="player.graveyard.length + player.exile.length > 0">
            Graveyard and exile: {{ [...player.graveyard, ...player.exile].map(cardText).join(', ') }}
          </p>
        </section>
      </div>
    </section>

    <section
      class="table-block"
      aria-labelledby="playtest-stack-title"
    >
      <h3 id="playtest-stack-title">
        Stack
      </h3>
      <p
        v-if="session.table.stack.length === 0"
        class="field-hint"
      >
        The stack is empty.
      </p>
      <ol
        v-else
        class="zone-list"
      >
        <li
          v-for="item in session.table.stack"
          :key="item.id"
        >
          {{ item.card?.name ?? 'An ability' }}, controlled by {{ seatName(item.controllerId) }}
        </li>
      </ol>
    </section>

    <section
      class="table-block"
      aria-labelledby="playtest-log-title"
      data-testid="playtest-log"
    >
      <h3 id="playtest-log-title">
        Action Log
      </h3>
      <p
        v-if="session.actionLog.length === 0"
        class="field-hint"
      >
        No actions yet.
      </p>
      <ol
        v-else
        class="zone-list"
      >
        <li
          v-for="entry in session.actionLog"
          :key="entry.index"
        >
          {{ logLine(entry) }}
        </li>
      </ol>
    </section>
  </section>
</template>

<style scoped>
.playtest-table {
  display: grid;
  gap: var(--space-xl);
  margin-top: var(--space-xxl);
  min-width: 0;
}

.table-summary p {
  margin: var(--space-xs) 0 0;
}

.table-block {
  min-width: 0;
  padding: var(--space-lg) var(--space-xl);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.table-block h3 {
  margin-top: 0;
}

.table-block h4 {
  margin: var(--space-md) 0 var(--space-xxs);
  overflow-wrap: anywhere;
}

.zones,
.opponents {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(14rem, 1fr));
  gap: var(--space-sm) var(--space-xl);
}

.opponent p {
  margin: var(--space-xxs) 0 0;
  overflow-wrap: anywhere;
}

.zone-list {
  margin: 0;
  padding-inline-start: var(--space-xl);
  line-height: var(--leading-body);
  overflow-wrap: anywhere;
}

.continue-button {
  margin-top: var(--space-md);
}
</style>
