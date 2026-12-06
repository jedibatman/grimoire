<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, ref, shallowRef, useTemplateRef } from 'vue'
import { RouterLink } from 'vue-router'

import { deleteDeck, type DeckSummary } from '@/api'
import { notify } from '@/shared/notices'
import { useFocusRecovery } from '@/shared/focusRecovery'

import DeckConfirmDialog from './DeckConfirmDialog.vue'
import DeckProblem from './DeckProblem.vue'
import { busyMessage, conflictMessage, dateLabel, formatLabel, plural } from './presentation'
import { deckListQuery, useOwner, useStoreWorkspace } from './queries'

const owner = useOwner()
const cache = useStoreWorkspace()

const list = useQuery(() => ({ ...deckListQuery(owner.value), enabled: owner.value !== '' }))

const outcome = computed(() => list.data.value)
const problem = computed(() => (outcome.value && !outcome.value.ok ? outcome.value.problem : null))
const showProblem = computed(() => list.isError.value || problem.value !== null)
const decks = computed<readonly DeckSummary[] | null>(() => (outcome.value?.ok ? outcome.value.data.decks : null))
const loading = computed(() => !showProblem.value && decks.value === null)

const statusText = computed(() => {
  if (loading.value) {
    return 'Loading decks…'
  }
  if (showProblem.value) {
    return list.isFetching.value ? 'Checking the decks again…' : 'The decks could not be shown.'
  }
  const count = decks.value?.length ?? 0
  return count === 0 ? 'You have no decks yet.' : `Showing ${plural(count, 'deck')}, most recently updated first.`
})

function retry(): void {
  void list.refetch()
}

// Delete: a confirmed delete moves focus to a named fallback, because the Delete control that
// opened the dialog leaves with its row.
const deleteDialog = useTemplateRef<InstanceType<typeof DeckConfirmDialog>>('delete-dialog')
const deleting = shallowRef<DeckSummary | null>(null)
const deleteBusy = ref(false)
const deleteMessage = ref<string | null>(null)
/** The deck whose link takes focus after a confirmed delete; `null` means the list heading. */
let focusFallback: string | null = null

function askDelete(deck: DeckSummary, event: MouseEvent): void {
  // An answer still in flight would close or relabel a dialog opened for another deck.
  if (deleteBusy.value) {
    notify({ tone: 'failure', text: busyMessage })
    return
  }
  deleting.value = deck
  deleteMessage.value = null
  deleteDialog.value?.open(event.currentTarget instanceof HTMLElement ? event.currentTarget : null)
}

async function confirmDelete(): Promise<void> {
  const deck = deleting.value
  if (deck === null || deleteBusy.value) {
    return
  }
  // 1. The fallback comes from the rows as they are now: the next row, else the previous one.
  const rows = decks.value ?? []
  const index = rows.findIndex((row) => row.id === deck.id)
  focusFallback = rows[index + 1]?.id ?? rows[index - 1]?.id ?? null

  deleteBusy.value = true
  deleteMessage.value = null
  const deleted = await deleteDeck(deck.id)
  deleteBusy.value = false

  // A 404 means the deck is already gone (deleted in another tab): the same as a delete.
  if (deleted.ok || deleted.problem.kind === 'not-found') {
    // 2. Close first, so focus is back on the Delete control inside the list.
    deleteDialog.value?.close()
    // 3. Then refetch; focus recovery sees the control leave and moves to the fallback.
    cache.forget(deck.id)
    await cache.invalidateList()
    // 4. Announce the outcome.
    notify({ tone: 'success', text: deleted.ok ? `${deck.name} was deleted.` : `${deck.name} was already deleted.` })
    return
  }
  deleteMessage.value =
    deleted.problem.kind === 'deck-conflict'
      ? conflictMessage
      : deleted.problem.kind === 'decks-unavailable'
        ? 'Decks are unavailable right now. Try again later.'
        : 'The deck could not be deleted. Try again.'
  if (deleteDialog.value?.isOpen()) {
    deleteDialog.value.focusConfirm()
  } else {
    // Cancel or Escape closed the dialog while the request was in flight.
    notify({ tone: 'failure', text: deleteMessage.value })
  }
}

const listRegion = useTemplateRef<HTMLElement>('list-region')

function fallbackFocus(): HTMLElement | null {
  const row = focusFallback === null ? null : document.getElementById(rowLinkId(focusFallback))
  return row ?? listRegion.value?.querySelector<HTMLElement>('h2[tabindex="-1"]') ?? listRegion.value
}

useFocusRecovery(() => [decks.value, showProblem.value], listRegion, fallbackFocus)

function rowLinkId(id: string): string {
  return `deck-link-${id}`
}
</script>

<template>
  <section
    class="decks-page"
    aria-labelledby="decks-title"
  >
    <header class="decks-header">
      <div>
        <h1
          id="decks-title"
          tabindex="-1"
        >
          Decks
        </h1>
        <p class="lede">
          Build decks from the catalog, import deck lists, and see what your collection already covers.
        </p>
      </div>
      <RouterLink
        class="button"
        :to="{ name: 'deck-new' }"
      >
        New deck
      </RouterLink>
    </header>

    <p
      class="decks-status"
      role="status"
      aria-live="polite"
    >
      {{ statusText }}
    </p>

    <DeckProblem
      v-if="showProblem"
      :problem="list.isError.value ? null : problem"
      :retrying="list.isFetching.value"
      @retry="retry"
    />

    <div
      v-else-if="decks"
      ref="list-region"
      class="list-region"
      tabindex="-1"
    >
      <section
        v-if="decks.length === 0"
        class="empty-panel"
        aria-labelledby="decks-empty-title"
      >
        <h2
          id="decks-empty-title"
          tabindex="-1"
        >
          No Decks Yet
        </h2>
        <p>Create a deck to start building from the catalog, or paste a deck list when you create it.</p>
      </section>

      <section
        v-else
        aria-labelledby="decks-list-title"
      >
        <h2
          id="decks-list-title"
          tabindex="-1"
        >
          Your Decks
        </h2>
        <ul class="deck-rows">
          <li
            v-for="deck in decks"
            :key="deck.id"
            class="deck-row"
          >
            <div class="deck-row-main">
              <h3 class="deck-row-name">
                <RouterLink
                  :id="rowLinkId(deck.id)"
                  :to="{ name: 'deck', params: { id: deck.id } }"
                >
                  {{ deck.name }}
                </RouterLink>
              </h3>
              <p class="deck-row-meta">
                {{ formatLabel(deck.format) }} · Updated {{ dateLabel(deck.updatedAt) }}
              </p>
            </div>
            <div class="deck-row-actions">
              <RouterLink
                class="button button-secondary"
                :to="{ name: 'deck-edit', params: { id: deck.id } }"
                :aria-label="`Edit ${deck.name}`"
              >
                Edit
              </RouterLink>
              <button
                type="button"
                class="button button-secondary"
                aria-haspopup="dialog"
                :aria-label="`Delete ${deck.name}`"
                @click="askDelete(deck, $event)"
              >
                Delete
              </button>
            </div>
          </li>
        </ul>
      </section>
    </div>

    <DeckConfirmDialog
      ref="delete-dialog"
      id-prefix="deck-delete"
      :question="deleting ? `Delete ${deleting.name}?` : ''"
      detail="The deck, its cards, and its commanders are removed. This cannot be undone."
      confirm-label="Confirm Delete"
      :message="deleteMessage"
      :busy="deleteBusy"
      @confirm="confirmDelete"
    />
  </section>
</template>

<style scoped>
/* A grid item of the main landmark: without this, a wide table's minimum width widens the page. */
.decks-page {
  width: 100%;
  min-width: 0;
}

.decks-header {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  justify-content: space-between;
  gap: var(--space-lg);
}

.decks-status {
  margin: var(--space-lg) 0 0;
  color: var(--muted);
}

.list-region {
  margin-top: var(--space-xxl);
}

.list-region:focus-visible {
  outline-offset: var(--focus-offset-region);
}

.empty-panel,
.deck-row {
  min-width: 0;
  padding: var(--pad-panel);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.empty-panel h2 {
  margin-top: 0;
}

.deck-rows {
  display: grid;
  gap: var(--space-lg);
  margin: var(--space-lg) 0 0;
  padding: 0;
  list-style: none;
}

.deck-row {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: var(--space-lg);
}

@media (width >= 48rem) {
  .deck-row {
    grid-template-columns: minmax(0, 1fr) auto;
    align-items: center;
  }
}

.deck-row-name {
  margin: 0;
  font-family: inherit;
  font-size: var(--type-md);
  overflow-wrap: anywhere;
}

.deck-row-meta {
  margin: var(--space-xs) 0 0;
  color: var(--muted);
}

.deck-row-actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-sm);
}
</style>
