<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, useTemplateRef, watch } from 'vue'
import { RouterLink, useRoute, useRouter, type LocationQuery } from 'vue-router'

import type { ApiProblem, DeckWorkspace } from '@/api'
import { useFocusRecovery } from '@/shared/focusRecovery'

import DeckCanvas from './DeckCanvas.vue'
import DeckCommanderSlot from './DeckCommanderSlot.vue'
import DeckImportPanel from './DeckImportPanel.vue'
import DeckProblem from './DeckProblem.vue'
import DeckReportPanel from './DeckReportPanel.vue'
import DeckSearchPanel from './DeckSearchPanel.vue'
import {
  canonicalWorkspaceQuery,
  deckCopies,
  formatLabel,
  normalizeDeckId,
  playtestPath,
  plural,
  resolvesToRegisteredRoute,
  workspaceQueryFor,
  workspaceViewState,
  type DeckGroup,
  type DeckView,
} from './presentation'
import { deckWorkspaceQuery, provideDeckWorkspace, useOwner } from './queries'

const route = useRoute()
const router = useRouter()
const owner = useOwner()

const id = computed(() => normalizeDeckId(route.params['id']))

const query = useQuery(() => ({
  ...deckWorkspaceQuery(owner.value, id.value ?? ''),
  enabled: owner.value !== '' && id.value !== null,
}))

const notFound: ApiProblem = { kind: 'not-found', status: 404, title: null, traceId: null }
const workspace = computed<DeckWorkspace | null>(() => (query.data.value?.ok ? query.data.value.data : null))
const problem = computed<{ problem: ApiProblem | null } | null>(() => {
  if (id.value === null) {
    // A malformed identifier is not-found in place, without a request.
    return { problem: notFound }
  }
  if (query.isError.value) {
    return { problem: null }
  }
  const outcome = query.data.value
  return outcome && !outcome.ok ? { problem: outcome.problem } : null
})

provideDeckWorkspace(
  computed(() => id.value ?? ''),
  workspace,
)

// The view state lives in the URL: an invalid `view` or `group` is dropped without adding history.
const viewState = computed(() => workspaceViewState(route.query))
watch(
  () => route.query,
  (current: LocationQuery) => {
    if (route.name !== 'deck') {
      return
    }
    const canonical = canonicalWorkspaceQuery(current)
    if (canonical !== null) {
      void router.replace({ name: 'deck', params: route.params, query: canonical })
    }
  },
  { immediate: true },
)

function setView(view: DeckView): void {
  void router.replace({ name: 'deck', params: route.params, query: workspaceQueryFor(route.query, view, viewState.value.group) })
}

function setGroup(group: DeckGroup): void {
  void router.replace({ name: 'deck', params: route.params, query: workspaceQueryFor(route.query, viewState.value.view, group) })
}

/** A Commander deck links to its playtest only once that path is a registered route. */
const playtest = computed(() => {
  const current = workspace.value
  if (current === null || current.deck.format !== 'commander') {
    return null
  }
  const path = playtestPath(current.deck.id)
  return resolvesToRegisteredRoute(router, path) ? path : null
})

const showCommanderSlot = computed(
  () => workspace.value !== null && (workspace.value.deck.format === 'commander' || workspace.value.commanders.length > 0),
)

const statusText = computed(() => {
  if (problem.value) {
    return query.isFetching.value ? 'Checking the deck again…' : 'The deck could not be shown.'
  }
  if (workspace.value === null) {
    return 'Loading deck…'
  }
  return ''
})

const title = computed(() => {
  if (workspace.value) {
    return workspace.value.deck.name
  }
  return problem.value?.problem?.kind === 'not-found' ? 'Deck Not Found' : 'Deck'
})

function retry(): void {
  void query.refetch()
}

const pageRoot = useTemplateRef<HTMLElement>('page-root')
const heading = useTemplateRef<HTMLElement>('heading')

/**
 * Which page the view shows. Focus recovery here acts only when this changes; a removal inside a
 * shown deck is the canvas's or command zone's to recover, so focus never detours through here.
 */
const pageState = computed(() => {
  if (problem.value) {
    return `problem:${problem.value.problem?.kind ?? 'unexpected'}`
  }
  return workspace.value === null ? 'loading' : `deck:${workspace.value.deck.id}`
})

useFocusRecovery(pageState, pageRoot, heading)

// The command zone leaves a non-Commander deck with its last commander, taking its own focus
// recovery with it; the Cards heading follows it.
useFocusRecovery(showCommanderSlot, pageRoot, () => document.getElementById('deck-canvas-title'))
</script>

<template>
  <section
    ref="page-root"
    class="deck-page"
    aria-labelledby="deck-title"
  >
    <header class="deck-header">
      <div class="deck-heading">
        <p class="eyebrow">
          Deck
        </p>
        <h1
          id="deck-title"
          ref="heading"
          tabindex="-1"
        >
          {{ title }}
        </h1>
        <p
          v-if="workspace"
          class="lede"
        >
          {{ formatLabel(workspace.deck.format) }} deck · {{ plural(deckCopies(workspace), 'copy', 'copies') }}
        </p>
        <p
          v-if="workspace?.deck.notes"
          class="deck-notes"
        >
          {{ workspace.deck.notes }}
        </p>
      </div>
      <nav
        class="deck-actions"
        aria-label="Deck actions"
      >
        <RouterLink
          class="button button-secondary"
          :to="{ name: 'decks' }"
        >
          All decks
        </RouterLink>
        <RouterLink
          v-if="workspace"
          class="button button-secondary"
          :to="{ name: 'deck-edit', params: { id: workspace.deck.id } }"
        >
          Edit deck
        </RouterLink>
        <RouterLink
          v-if="playtest"
          class="button"
          :to="playtest"
        >
          Playtest
        </RouterLink>
      </nav>
    </header>

    <p
      class="deck-status"
      role="status"
      aria-live="polite"
    >
      {{ statusText }}
    </p>

    <DeckProblem
      v-if="problem"
      :problem="problem.problem"
      :retrying="query.isFetching.value"
      @retry="retry"
    />

    <!-- Keyed by deck, so moving to another deck never carries a held preview or search over. -->
    <div
      v-else-if="workspace"
      :key="workspace.deck.id"
      class="deck-workspace-body"
    >
      <DeckCommanderSlot v-if="showCommanderSlot" />
      <DeckCanvas
        :view="viewState.view"
        :group="viewState.group"
        @update:view="setView"
        @update:group="setGroup"
      />
      <DeckSearchPanel />
      <DeckImportPanel />
      <DeckReportPanel :report="workspace.report" />
    </div>
  </section>
</template>

<style scoped>
/* A grid item of the main landmark: without this, a wide table's minimum width widens the page. */
.deck-page {
  width: 100%;
  min-width: 0;
}

.deck-header {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  justify-content: space-between;
  gap: var(--space-lg);
}

.deck-heading {
  min-width: 0;
}

.deck-heading h1 {
  overflow-wrap: anywhere;
}

.deck-notes {
  max-width: 58ch;
  margin: var(--space-md) 0 0;
  color: var(--muted);
  white-space: pre-line;
  overflow-wrap: anywhere;
}

.deck-actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-sm);
}

.deck-status {
  margin: var(--space-lg) 0 0;
  color: var(--muted);
}

.deck-status:empty {
  position: absolute;
  width: 1px;
  height: 1px;
  overflow: hidden;
  clip-path: inset(50%);
}
</style>
