<script setup lang="ts">
import { computed, ref, shallowRef, useTemplateRef } from 'vue'

import { removeDeckCommander, type DeckCommander } from '@/api'
import { notify } from '@/shared/notices'
import ManaSymbols from '@/shared/cards/ManaSymbols.vue'
import { useFocusRecovery } from '@/shared/focusRecovery'

import DeckConfirmDialog from './DeckConfirmDialog.vue'
import { busyMessage, conflictMessage, formatLabel, itemGoneMessage, manaTokens } from './presentation'
import { useDeckWorkspace } from './queries'

const context = useDeckWorkspace()

const commanders = computed(() => [...(context.workspace.value?.commanders ?? [])].sort((a, b) => a.position - b.position))
const isCommanderDeck = computed(() => context.workspace.value?.deck.format === 'commander')

function commanderName(commander: DeckCommander): string {
  return commander.card?.name ?? 'Unknown card'
}

function removeId(commander: DeckCommander): string {
  return `deck-commander-${commander.id}-remove`
}

const removeDialog = useTemplateRef<InstanceType<typeof DeckConfirmDialog>>('remove-dialog')
const removing = shallowRef<DeckCommander | null>(null)
const busy = ref(false)
const removeMessage = ref<string | null>(null)
/** The commander whose Remove button takes focus after a removal; `null` means the slot heading. */
let focusFallback: string | null = null

function askRemove(commander: DeckCommander, event: MouseEvent): void {
  // An answer still in flight would close or relabel a dialog opened for another commander.
  if (busy.value) {
    notify({ tone: 'failure', text: busyMessage })
    return
  }
  removing.value = commander
  removeMessage.value = null
  removeDialog.value?.open(event.currentTarget instanceof HTMLElement ? event.currentTarget : null)
}

async function confirmRemove(): Promise<void> {
  const commander = removing.value
  if (commander === null || busy.value) {
    return
  }
  const list = commanders.value
  const index = list.findIndex((candidate) => candidate.id === commander.id)
  const neighbor = list[index + 1] ?? list[index - 1] ?? null
  focusFallback = neighbor ? removeId(neighbor) : null

  busy.value = true
  removeMessage.value = null
  const outcome = await removeDeckCommander(context.deckId.value, commander.id)
  busy.value = false

  if (outcome.ok || outcome.problem.kind === 'deck-item-not-found') {
    removeDialog.value?.close()
    await context.settle(outcome, `${commanderName(commander)} is no longer a commander.`, itemGoneMessage)
    return
  }
  if (outcome.problem.kind === 'not-found' || outcome.problem.kind === 'decks-unavailable') {
    removeDialog.value?.close()
    context.replace(outcome.problem)
    return
  }
  removeMessage.value =
    outcome.problem.kind === 'deck-conflict' ? conflictMessage : 'The commander could not be removed. Try again.'
  if (removeDialog.value?.isOpen()) {
    removeDialog.value.focusConfirm()
  } else {
    // Cancel or Escape closed the dialog while the request was in flight.
    notify({ tone: 'failure', text: removeMessage.value })
  }
}

const slot = useTemplateRef<HTMLElement>('slot')
const heading = useTemplateRef<HTMLElement>('heading')

function fallbackFocus(): HTMLElement | null {
  const neighbor = focusFallback === null ? null : document.getElementById(focusFallback)
  // The slot leaves a non-Commander deck with its last commander; the Cards heading follows it.
  return neighbor ?? (heading.value?.isConnected ? heading.value : document.getElementById('deck-canvas-title'))
}

useFocusRecovery(() => context.workspace.value, slot, fallbackFocus)
</script>

<template>
  <section
    ref="slot"
    class="commander-slot"
    aria-labelledby="deck-commander-title"
  >
    <h2
      id="deck-commander-title"
      ref="heading"
      tabindex="-1"
    >
      Command Zone
    </h2>
    <p
      v-if="commanders.length === 0"
      class="field-hint"
    >
      No commander yet. Use a card’s actions or the catalog search to set one.
    </p>
    <p
      v-else-if="!isCommanderDeck"
      class="field-hint"
    >
      This {{ formatLabel(context.workspace.value?.deck.format ?? '') }} deck still has commanders from an earlier format.
    </p>
    <ul
      v-if="commanders.length > 0"
      class="commander-list"
    >
      <li
        v-for="commander in commanders"
        :key="commander.id"
        class="commander-card"
      >
        <div class="commander-body">
          <p class="commander-name">
            {{ commanderName(commander) }}
            <ManaSymbols
              v-if="commander.card?.manaCost"
              :tokens="manaTokens(commander.card.manaCost)"
              size="inline"
            />
          </p>
          <p class="field-hint">
            {{ formatLabel(commander.role) }}<template v-if="commander.card?.typeLine">
              · {{ commander.card.typeLine }}
            </template>
          </p>
        </div>
        <button
          :id="removeId(commander)"
          type="button"
          class="button button-secondary"
          aria-haspopup="dialog"
          :aria-label="`Remove ${commanderName(commander)} as commander`"
          @click="askRemove(commander, $event)"
        >
          Remove
        </button>
      </li>
    </ul>

    <DeckConfirmDialog
      ref="remove-dialog"
      id-prefix="deck-remove-commander"
      :question="removing ? `Remove ${commanderName(removing)} as commander?` : ''"
      detail="The card leaves the command zone and is not added back to the deck."
      confirm-label="Confirm Remove"
      :message="removeMessage"
      :busy="busy"
      @confirm="confirmRemove"
    />
  </section>
</template>

<style scoped>
.commander-slot {
  margin-top: var(--space-section);
  padding: var(--pad-panel);
  border: 1px solid var(--border);
  border-left: var(--stripe-width) solid var(--accent);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.commander-list {
  display: grid;
  gap: var(--space-md);
  margin: var(--space-lg) 0 0;
  padding: 0;
  list-style: none;
}

.commander-card {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-md);
}

.commander-body {
  min-width: 0;
}

.commander-name {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-xs);
  margin: 0;
  color: var(--text-strong);
  font-weight: var(--weight-strong);
  overflow-wrap: anywhere;
}

.commander-body .field-hint {
  margin-top: var(--space-xxs);
}
</style>
