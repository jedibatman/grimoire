<script setup lang="ts">
import { computed, ref, shallowRef, useTemplateRef } from 'vue'

import { designateDeckCommander, removeDeckEntry, updateDeckEntry, type ApiProblem } from '@/api'
import ManaSymbols from '@/shared/cards/ManaSymbols.vue'
import { safeHttpsUrl } from '@/shared/cards/presentation'
import SetBadge from '@/shared/cards/SetBadge.vue'
import { announce } from '@/shared/announcer'
import { useFocusRecovery } from '@/shared/focusRecovery'

import DeckCardMenu, { type CardMenuItem } from './DeckCardMenu.vue'
import DeckConfirmDialog from './DeckConfirmDialog.vue'
import {
  canvasCards,
  canvasGroups,
  busyMessage,
  conflictMessage,
  deckGroups,
  deckViews,
  itemGoneMessage,
  manaTokens,
  money,
  plural,
  sectionLabel,
  type CanvasCard,
  type DeckGroup,
  type DeckView,
} from './presentation'
import { useDeckWorkspace } from './queries'

const props = defineProps<{ view: DeckView; group: DeckGroup }>()
const emit = defineEmits<{ 'update:view': [view: DeckView]; 'update:group': [group: DeckGroup] }>()

const context = useDeckWorkspace()

const isCommanderDeck = computed(() => context.workspace.value?.deck.format === 'commander')
const cards = computed(() => (context.workspace.value ? canvasCards(context.workspace.value) : []))
const groups = computed(() =>
  canvasGroups(
    cards.value,
    props.group,
    (context.workspace.value?.commanders ?? []).map((commander) => commander.oracleCardId),
  ),
)
/** The cards in screen order, for the focus fallback after a card leaves. */
const ordered = computed(() => groups.value.flatMap((group) => group.cards))
const copies = computed(() => cards.value.reduce((total, card) => total + card.entry.quantity, 0))

function menuId(card: CanvasCard): string {
  return `deck-card-${card.entry.id}`
}

function menuItems(card: CanvasCard): CardMenuItem[] {
  const items: CardMenuItem[] = [
    { key: 'increase', label: 'Add one copy' },
    {
      key: 'decrease',
      label: 'Remove one copy',
      disabledReason: card.entry.quantity <= 1 ? 'Only one copy is in the deck. Use Remove from deck.' : null,
    },
  ]
  if (isCommanderDeck.value) {
    items.push({ key: 'commander', label: 'Set as commander' })
  }
  items.push({ key: 'remove', label: 'Remove from deck' })
  return items
}

const busy = ref(false)
/** The card whose menu button takes focus after a card leaves; `null` means the canvas heading. */
let focusFallback: string | null = null

function recordFallback(card: CanvasCard): void {
  const index = ordered.value.findIndex((candidate) => candidate.entry.id === card.entry.id)
  const neighbor = ordered.value[index + 1] ?? ordered.value[index - 1] ?? null
  focusFallback = neighbor ? menuId(neighbor) : null
}

function firstMessage(problem: ApiProblem | null, fallback: string): string {
  if (problem?.kind === 'validation') {
    return Object.values(problem.errors).flat()[0] ?? fallback
  }
  return fallback
}

async function changeQuantity(card: CanvasCard, quantity: number): Promise<void> {
  // A refresh after the change may remove the card, such as when it was already gone.
  recordFallback(card)
  busy.value = true
  const outcome = await updateDeckEntry(context.deckId.value, card.entry.id, quantity)
  busy.value = false
  const failure = 'The card could not be changed. Try again.'
  const problem = await context.settle(outcome, `${card.name}: ${plural(quantity, 'copy', 'copies')}.`, failure)
  if (problem) {
    void announce(firstMessage(problem, failure))
  }
}

async function setCommander(card: CanvasCard): Promise<void> {
  recordFallback(card)
  busy.value = true
  const outcome = await designateDeckCommander(context.deckId.value, {
    oracleCardId: card.entry.oracleCardId,
    catalogPrintId: card.entry.catalogPrintId,
  })
  busy.value = false
  const failure = `${card.name} could not be set as commander. Try again.`
  const problem = await context.settle(outcome, `${card.name} is now a commander.`, failure)
  if (problem) {
    void announce(firstMessage(problem, failure))
  }
}

// Remove: the confirm dialog names the card; a confirmed removal moves focus to a named fallback.
const removeDialog = useTemplateRef<InstanceType<typeof DeckConfirmDialog>>('remove-dialog')
const removing = shallowRef<CanvasCard | null>(null)
const removeMessage = ref<string | null>(null)

function onSelect(card: CanvasCard, key: string, opener: HTMLElement | null): void {
  if (busy.value) {
    void announce(busyMessage)
    return
  }
  switch (key) {
    case 'increase':
      void changeQuantity(card, card.entry.quantity + 1)
      break
    case 'decrease':
      void changeQuantity(card, card.entry.quantity - 1)
      break
    case 'commander':
      void setCommander(card)
      break
    case 'remove':
      removing.value = card
      removeMessage.value = null
      removeDialog.value?.open(opener)
      break
  }
}

async function confirmRemove(): Promise<void> {
  const card = removing.value
  if (card === null || busy.value) {
    return
  }
  recordFallback(card)
  busy.value = true
  removeMessage.value = null
  const outcome = await removeDeckEntry(context.deckId.value, card.entry.id)
  busy.value = false

  if (outcome.ok || outcome.problem.kind === 'deck-item-not-found') {
    // Close first, so focus is back on the card's menu button inside the canvas; the refreshed
    // deck then removes that button and focus recovery moves on to the fallback.
    removeDialog.value?.close()
    await context.settle(outcome, `Removed ${card.name} from the deck.`, itemGoneMessage)
    return
  }
  if (outcome.problem.kind === 'not-found' || outcome.problem.kind === 'decks-unavailable') {
    removeDialog.value?.close()
    context.replace(outcome.problem)
    return
  }
  removeMessage.value =
    outcome.problem.kind === 'deck-conflict' ? conflictMessage : 'The card could not be removed. Try again.'
  if (removeDialog.value?.isOpen()) {
    removeDialog.value.focusConfirm()
  } else {
    // Cancel or Escape closed the dialog while the request was in flight.
    void announce(removeMessage.value)
  }
}

const canvas = useTemplateRef<HTMLElement>('canvas')
const heading = useTemplateRef<HTMLElement>('heading')

function fallbackFocus(): HTMLElement | null {
  const target = focusFallback === null ? null : document.getElementById(`${focusFallback}-button`)
  return target ?? heading.value
}

useFocusRecovery(() => context.workspace.value, canvas, fallbackFocus)

function legalityClass(status: string): string {
  return `legality legality-${status.replace(/_/gu, '-')}`
}

function priceText(card: CanvasCard): string {
  return money(card.report?.unitPriceUsd) ?? 'No price'
}

function ownedText(card: CanvasCard): string | null {
  const report = card.report
  if (!report) {
    return null
  }
  return report.ownedQuantity === null
    ? 'Ownership unknown'
    : `${String(report.ownedQuantity)} of ${String(report.requiredQuantity)} owned`
}
</script>

<template>
  <section
    ref="canvas"
    class="deck-canvas"
    aria-labelledby="deck-canvas-title"
  >
    <div class="canvas-header">
      <h2
        id="deck-canvas-title"
        ref="heading"
        tabindex="-1"
      >
        Cards
      </h2>
      <p class="field-hint">
        {{ plural(cards.length, 'card') }} · {{ plural(copies, 'copy', 'copies') }}
      </p>
    </div>

    <div class="canvas-controls">
      <fieldset class="segmented">
        <legend>View</legend>
        <label
          v-for="option in deckViews"
          :key="option.value"
        >
          <input
            type="radio"
            name="deck-view"
            :value="option.value"
            :checked="view === option.value"
            @change="emit('update:view', option.value)"
          >
          <span>{{ option.label }}</span>
        </label>
      </fieldset>
      <div class="group-control">
        <label for="deck-group">Group by</label>
        <select
          id="deck-group"
          :value="group"
          @change="emit('update:group', ($event.target as HTMLSelectElement).value as DeckGroup)"
        >
          <option
            v-for="option in deckGroups"
            :key="option.value"
            :value="option.value"
          >
            {{ option.label }}
          </option>
        </select>
      </div>
    </div>

    <div
      v-if="cards.length === 0"
      class="canvas-empty"
    >
      <h3>No Cards Yet</h3>
      <p>Search the catalog below to add cards, or import a deck list.</p>
    </div>

    <div
      v-else
      class="canvas-groups"
      :data-view="view"
    >
      <section
        v-for="cardGroup in groups"
        :key="cardGroup.id"
        class="canvas-group"
        :aria-labelledby="`${cardGroup.id}-title`"
      >
        <h3 :id="`${cardGroup.id}-title`">
          {{ cardGroup.label }}
          <span class="group-count">{{ plural(cardGroup.copies, 'copy', 'copies') }}</span>
        </h3>
        <ul class="canvas-cards">
          <li
            v-for="card in cardGroup.cards"
            :key="card.entry.id"
            class="canvas-card"
          >
            <img
              v-if="view === 'grid' && safeHttpsUrl(card.entry.card?.displayPrint?.imageUri)"
              class="canvas-card-image"
              :src="safeHttpsUrl(card.entry.card?.displayPrint?.imageUri) ?? undefined"
              alt=""
              loading="lazy"
              referrerpolicy="no-referrer"
            >
            <div class="canvas-card-body">
              <p class="canvas-card-title">
                <span class="canvas-card-quantity">{{ card.entry.quantity }}×</span>
                <span class="canvas-card-name">{{ card.name }}</span>
                <ManaSymbols
                  v-if="card.entry.card?.manaCost"
                  :tokens="manaTokens(card.entry.card.manaCost)"
                  size="inline"
                />
              </p>
              <p
                v-if="card.typeLine && view !== 'stacks'"
                class="canvas-card-type"
              >
                {{ card.typeLine }}
              </p>
              <p
                v-if="!card.entry.card"
                class="canvas-card-type"
              >
                Card details unavailable
              </p>
              <ul
                v-if="view !== 'stacks'"
                class="canvas-card-facts"
                :aria-label="`${card.name} details`"
              >
                <li v-if="group !== 'section'">
                  {{ sectionLabel(card.entry.section) }}
                </li>
                <li v-if="card.entry.card?.displayPrint">
                  <SetBadge
                    :set-code="card.entry.card.displayPrint.setCode"
                    :icon-svg-uri="card.entry.card.displayPrint.iconSvgUri"
                  />
                  {{ card.entry.card.displayPrint.setCode.toUpperCase() }} #{{ card.entry.card.displayPrint.collectorNumber }}
                </li>
                <li v-if="card.report">
                  {{ priceText(card) }}
                </li>
                <li v-if="ownedText(card)">
                  {{ ownedText(card) }}
                </li>
                <li
                  v-if="card.report"
                  :class="legalityClass(card.report.formatLegalityStatus)"
                >
                  {{ card.report.formatLegalityLabel }}
                </li>
              </ul>
            </div>
            <DeckCardMenu
              :id="menuId(card)"
              :card-name="card.name"
              :items="menuItems(card)"
              @select="(key, opener) => onSelect(card, key, opener)"
            />
          </li>
        </ul>
      </section>
    </div>

    <DeckConfirmDialog
      ref="remove-dialog"
      id-prefix="deck-remove-card"
      :question="removing ? `Remove ${removing.name} from the deck?` : ''"
      :detail="removing ? `Every copy in ${sectionLabel(removing.entry.section)} is removed.` : ''"
      confirm-label="Confirm Remove"
      :message="removeMessage"
      :busy="busy"
      @confirm="confirmRemove"
    />
  </section>
</template>

<style scoped>
.deck-canvas {
  margin-top: 2rem;
}

.canvas-header {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  gap: 0.5rem 1rem;
}

.canvas-controls {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  gap: 1rem;
  margin-top: 1rem;
}

.segmented {
  display: inline-flex;
  flex-wrap: wrap;
  margin: 0;
  padding: 0.2rem;
  border: 1px solid var(--control-border);
  border-radius: 0.55rem;
  gap: 0.2rem;
}

.segmented legend {
  float: left;
  align-self: center;
  margin-inline-end: 0.5rem;
  padding-inline: 0.35rem;
  color: var(--muted);
  font-weight: 650;
}

.segmented label {
  display: inline-flex;
  min-height: 2.5rem;
  align-items: center;
  gap: 0.35rem;
  padding: 0.25rem 0.65rem;
  border-radius: 0.4rem;
  cursor: pointer;
}

.segmented label:has(input:checked) {
  color: var(--on-accent);
  background: var(--accent);
  font-weight: 700;
}

.segmented input {
  margin: 0;
  accent-color: var(--text-strong);
}

.segmented label:has(input:focus-visible) {
  outline: 0.2rem solid var(--focus);
  outline-offset: 0.2rem;
}

.segmented input:focus-visible {
  outline: none;
}

.group-control {
  display: grid;
  gap: 0.35rem;
}

.group-control label {
  font-weight: 650;
}

.canvas-empty {
  margin-top: 1rem;
  padding: clamp(1rem, 3vw, 1.5rem);
  border: 1px dashed var(--control-border);
  border-radius: var(--radius-lg);
}

.canvas-empty h3 {
  margin: 0;
  font-family: inherit;
  font-size: 1.1rem;
}

.canvas-empty p {
  margin-bottom: 0;
  color: var(--muted);
}

.canvas-groups {
  display: grid;
  gap: 1.25rem;
  margin-top: 1rem;
}

.canvas-groups[data-view="stacks"] {
  grid-template-columns: repeat(auto-fill, minmax(min(100%, 15rem), 1fr));
  align-items: start;
}

.canvas-group h3 {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  gap: 0.5rem;
  margin: 0;
  font-family: inherit;
  font-size: 1.05rem;
}

.group-count {
  color: var(--muted);
  font-size: 0.85rem;
  font-weight: 400;
}

.canvas-cards {
  display: grid;
  gap: 0.5rem;
  margin: 0.6rem 0 0;
  padding: 0;
  list-style: none;
}

[data-view="grid"] .canvas-cards {
  grid-template-columns: repeat(auto-fill, minmax(min(100%, 13rem), 1fr));
}

.canvas-card {
  display: flex;
  min-width: 0;
  align-items: flex-start;
  gap: 0.6rem;
  padding: 0.6rem 0.75rem;
  border: 1px solid var(--border);
  border-radius: 0.55rem;
  background: var(--surface);
}

[data-view="grid"] .canvas-card {
  flex-wrap: wrap;
}

.canvas-card-image {
  width: 100%;
  border-radius: 0.45rem;
}

.canvas-card-body {
  flex: 1;
  min-width: 0;
}

.canvas-card-title {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.35rem;
  margin: 0;
  color: var(--text-strong);
  font-weight: 650;
  overflow-wrap: anywhere;
}

.canvas-card-quantity {
  color: var(--muted);
  font-variant-numeric: tabular-nums;
}

.canvas-card-type {
  margin: 0.25rem 0 0;
  color: var(--muted);
  font-size: 0.9rem;
  overflow-wrap: anywhere;
}

.canvas-card-facts {
  display: flex;
  flex-wrap: wrap;
  gap: 0.35rem;
  margin: 0.45rem 0 0;
  padding: 0;
  list-style: none;
}

.canvas-card-facts li {
  display: inline-flex;
  align-items: center;
  gap: 0.3rem;
  padding: 0.1rem 0.5rem;
  border: 1px solid var(--control-border);
  border-radius: 999px;
  font-size: 0.82rem;
}

.canvas-card-facts :deep(.set-badge) {
  width: 1.2rem;
  height: 1.2rem;
}

.legality-legal {
  border-color: var(--success);
  color: var(--success-text);
}

.legality-banned,
.legality-not-legal {
  border-color: var(--danger);
  color: var(--danger-text);
}

.legality-restricted {
  border-color: var(--warning);
  color: var(--warning-text);
}
</style>
