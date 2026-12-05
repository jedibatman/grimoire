<script setup lang="ts">
import { computed } from 'vue'

import type { PlaytestReadiness } from '@/api'

import { blockerText, readinessSummary, seatName } from './presentation'

const props = defineProps<{ readiness: PlaytestReadiness }>()

const facts = computed(() => {
  const value = props.readiness.facts
  return [
    { label: 'Ruleset', value: value.rulesetVersion ? `${value.rulesetVersion} (${value.rulesetStatus ?? 'unknown'})` : 'Missing' },
    { label: 'Banlist', value: value.banlistStatus ?? 'Missing' },
    { label: 'Unresolved banlist entries', value: String(value.banlistUnresolvedEntryCount) },
    { label: 'Catalog', value: value.catalogReady ? 'Ready' : 'Not ready' },
    { label: 'Capability bundle', value: value.capabilityBundleVersion },
    { label: 'Unsupported cards', value: String(value.unsupportedCardCount) },
  ]
})

const blockedDecks = computed(() => props.readiness.decks.filter((deck) => deck.blockers.length > 0))
</script>

<template>
  <section
    class="readiness"
    :class="{ 'readiness-ready': readiness.ready }"
    aria-labelledby="playtest-readiness-title"
    data-testid="playtest-readiness"
  >
    <h3
      id="playtest-readiness-title"
      tabindex="-1"
    >
      Readiness
    </h3>
    <p class="readiness-summary">
      {{ readinessSummary(readiness) }}
    </p>

    <template v-if="!readiness.ready">
      <section
        v-if="readiness.blockers.length > 0"
        aria-labelledby="playtest-table-blockers"
      >
        <h4 id="playtest-table-blockers">
          Table blockers
        </h4>
        <ul class="blocker-list">
          <li
            v-for="(blocker, index) in readiness.blockers"
            :key="`${blocker.code}:${index}`"
            :data-blocker="blocker.code"
          >
            {{ blockerText(blocker) }}
          </li>
        </ul>
      </section>
      <section
        v-for="deck in blockedDecks"
        :key="deck.deckId"
        :aria-labelledby="`playtest-deck-blockers-${deck.playerId}`"
      >
        <h4 :id="`playtest-deck-blockers-${deck.playerId}`">
          {{ seatName(deck.playerId) }}: {{ deck.deckName }}
        </h4>
        <ul class="blocker-list">
          <li
            v-for="(blocker, index) in deck.blockers"
            :key="`${blocker.code}:${index}`"
            :data-blocker="blocker.code"
          >
            {{ blockerText(blocker) }}
          </li>
        </ul>
      </section>
    </template>

    <dl class="readiness-facts">
      <div
        v-for="fact in facts"
        :key="fact.label"
      >
        <dt>{{ fact.label }}</dt>
        <dd>{{ fact.value }}</dd>
      </div>
    </dl>
  </section>
</template>

<style scoped>
.readiness {
  margin-top: 1.25rem;
  padding: 1rem 1.25rem;
  border: 1px solid var(--border);
  border-left: 0.3rem solid var(--danger);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.readiness-ready {
  border-left-color: var(--success);
}

.readiness h4 {
  margin: 1rem 0 0.25rem;
  overflow-wrap: anywhere;
}

.blocker-list {
  margin: 0;
  padding-inline-start: 1.25rem;
  line-height: 1.55;
  overflow-wrap: anywhere;
}

.readiness-facts {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(12rem, 1fr));
  gap: 0.5rem 1rem;
  margin: 1rem 0 0;
}

.readiness-facts dt {
  color: var(--muted);
  font-size: 0.9rem;
}

.readiness-facts dd {
  margin: 0;
  overflow-wrap: anywhere;
}
</style>
