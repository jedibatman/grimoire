<script setup lang="ts">
import { useQuery, useQueryClient } from '@tanstack/vue-query'
import { computed, nextTick, onBeforeUnmount, ref, shallowRef, useTemplateRef, watch } from 'vue'
import { onBeforeRouteLeave, onBeforeRouteUpdate, RouterLink, useRoute } from 'vue-router'

import {
  advancePlaytestSession,
  applyPlaytestAction,
  endPlaytestSession,
  getPlaytestSession,
  newCommandId,
  startPlaytest,
  type ApiOutcome,
  type ApiProblem,
  type PlaytestChoices,
  type PlaytestCommandResult,
  type PlaytestLegalAction,
  type PlaytestReadiness,
  type PlaytestSession,
} from '@/api'
import { announce } from '@/shared/announcer'
import { useFocusRecovery } from '@/shared/focusRecovery'
import { onBeforeSignOut, onUserStateDropped } from '@/shared/session'

import { readHandle, removeHandle, writeHandle } from './handle'
import PlaytestProblem from './PlaytestProblem.vue'
import PlaytestSetup from './PlaytestSetup.vue'
import PlaytestTable from './PlaytestTable.vue'
import {
  capacityMessage,
  catalogUnavailableMessage,
  commandFailedMessage,
  commandReusedMessage,
  commandUnconfirmedMessage,
  conflictMessage,
  decksUnavailableCommandMessage,
  decksUnavailableMessage,
  endedMessage,
  notReadyMessage,
  rejectedMessage,
  sessionOpponents,
  staleMessage,
  startedMessage,
  startFailedMessage,
  stopReasonMessage,
} from './presentation'
import { normalizeDeckId, playtestQueryKeys, readinessQuery, setupQuery, useOwner } from './queries'

/** A message shown beside the setup or the table; announcements go to the app's polite region. */
interface Notice {
  text: string
  tone: 'info' | 'error'
}

const route = useRoute()
const owner = useOwner()
const queryClient = useQueryClient()

const id = computed(() => normalizeDeckId(route.params['id']))

const setup = useQuery(() => ({
  ...setupQuery(owner.value, id.value ?? ''),
  enabled: owner.value !== '' && id.value !== null,
}))

/** The live session on screen; `null` at setup. */
const session = shallowRef<PlaytestSession | null>(null)
/** A stored handle is being read back after a reload. */
const resuming = ref(false)
/** A failure that replaces the page: the deck is gone, or playtesting or the session read is unavailable. */
const pageProblem = shallowRef<ApiProblem | null>(null)
/** What retrying the page problem does. */
let retryPage: (() => void) | null = null
const setupNotice = shallowRef<Notice | null>(null)
const tableNotice = shallowRef<Notice | null>(null)
/** A start, action, or continue is in flight; action controls are disabled meanwhile. */
const pending = ref(false)

/** The opponents in seat order, `p2` to `p4`; component memory only, never stored. */
const selection = ref<string[]>([])
/** The selection readiness was last asked for; readiness shows only while it is still the selection. */
const checkedSelection = ref<string[] | null>(null)

const readinessEnabled = computed(
  () =>
    owner.value !== '' &&
    id.value !== null &&
    session.value === null &&
    checkedSelection.value !== null &&
    sameSelection(checkedSelection.value, selection.value),
)

const readiness = useQuery(() => ({
  ...readinessQuery(owner.value, id.value ?? '', checkedSelection.value ?? []),
  enabled: readinessEnabled.value,
}))

const readinessOutcome = computed<ApiOutcome<PlaytestReadiness> | null>(() =>
  readinessEnabled.value ? (readiness.data.value ?? null) : null,
)

function sameSelection(left: readonly string[], right: readonly string[]): boolean {
  return left.length === right.length && left.every((deckId, index) => deckId === right[index])
}

const notFound: ApiProblem = { kind: 'not-found', status: 404, title: null, traceId: null }

/** The page-level problem: a malformed deck, a failed resume or start, or a failed setup read. */
const problem = computed<{ problem: ApiProblem | null } | null>(() => {
  if (id.value === null) {
    return { problem: notFound }
  }
  if (session.value !== null) {
    return null
  }
  if (pageProblem.value !== null) {
    return { problem: pageProblem.value }
  }
  if (setup.isError.value) {
    return { problem: null }
  }
  const outcome = setup.data.value
  return outcome && !outcome.ok ? { problem: outcome.problem } : null
})

const setupData = computed(() => (setup.data.value?.ok ? setup.data.value.data : null))

const statusText = computed(() => {
  if (problem.value) {
    const retrying = pageProblem.value !== null ? resuming.value : setup.isFetching.value
    return retrying ? 'Checking again…' : 'The playtest could not be shown.'
  }
  if (resuming.value) {
    return 'Resuming your playtest…'
  }
  if (session.value === null && setupData.value === null) {
    return 'Loading playtest setup…'
  }
  return ''
})

const deckName = computed(() => {
  const fromSession = session.value?.players.find((player) => player.playerId === 'p1')?.deckName
  return fromSession ?? setupData.value?.deck.name ?? null
})

const setupView = useTemplateRef<InstanceType<typeof PlaytestSetup>>('setup-view')
const tableView = useTemplateRef<InstanceType<typeof PlaytestTable>>('table-view')
const pageRoot = useTemplateRef<HTMLElement>('page-root')

/** Which panel shows: a problem, the resume wait, the table, or setup. */
const panel = computed(() => {
  if (problem.value) {
    return 'problem'
  }
  if (session.value) {
    return 'table'
  }
  return resuming.value ? 'resuming' : 'setup'
})

/** The heading of whatever panel now shows, else the page heading. */
function panelHeading(): HTMLElement | null {
  for (const heading of ['playtest-problem-title', 'playtest-table-title', 'playtest-setup-title', 'playtest-heading']) {
    const element = document.getElementById(heading)
    if (element) {
      return element
    }
  }
  return null
}

// A panel swap (Try Again or Check Again succeeding, or a mid-game problem replacing the table)
// removes the control that had focus; focus moves to the new panel's heading instead of the body.
useFocusRecovery(panel, pageRoot, panelHeading)

async function focusSetup(): Promise<void> {
  await nextTick()
  setupView.value?.focusHeading()
}

async function focusTable(target: 'table' | 'actions'): Promise<void> {
  await nextTick()
  tableView.value?.focus(target)
}

// ---- Leaving, sign-out, and the stored handle ----

/**
 * Counts what this page is for: it moves on with each deck change, a leave, an unmount, and a
 * user change. A start, resume, or command that answers after its generation has passed writes
 * nothing, announces nothing, and ends a session it just started.
 */
let generation = 0

function isCurrent(token: number): boolean {
  return token === generation
}

/**
 * Ends the session this page holds: removes the entry and clears the table, then deletes the
 * session on the server; the returned promise settles with that request.
 */
async function endSession(): Promise<void> {
  const handle = readHandle()
  const sessionId = handle?.sessionId ?? session.value?.sessionId ?? null
  removeHandle()
  session.value = null
  if (sessionId !== null) {
    await endPlaytestSession(sessionId)
  }
}

/** Ends the session this page holds, best effort, without waiting for the server. */
function endHere(): void {
  void endSession()
}

// A route leave ends the session; a reload is not a leave, so the handle survives it.
onBeforeRouteLeave(() => {
  generation += 1
  endHere()
})

onBeforeRouteUpdate((to) => {
  if (normalizeDeckId(to.params['id']) !== id.value) {
    generation += 1
    endHere()
  }
})

// Sign-out, a sign-in elsewhere, or a principal change: the session belonged to the old user.
// The server no longer serves it to this browser, so only the entry is removed.
const stopListening = onUserStateDropped(() => {
  generation += 1
  removeHandle()
  session.value = null
  pending.value = false
})

// A sign-out started from this page's shell: end the session while the browser is still signed
// in, so it does not hold one of the user's slots until it idles out. Sign-out waits for this,
// within its own bound, before it signs the browser out.
// Start stays disabled meanwhile, and a start already in flight is waited for, so it ends what
// it opened instead of leaving it behind the sign-out.
const stopBeforeSignOut = onBeforeSignOut(async () => {
  generation += 1
  pending.value = true
  try {
    await Promise.all([endSession(), startRun])
  } finally {
    pending.value = false
  }
})
onBeforeUnmount(() => {
  generation += 1
  stopListening()
  stopBeforeSignOut()
})

function reset(): void {
  session.value = null
  pageProblem.value = null
  retryPage = null
  setupNotice.value = null
  tableNotice.value = null
  pending.value = false
  selection.value = []
  checkedSelection.value = null
}

async function resume(sessionId: string): Promise<void> {
  const token = generation
  resuming.value = true
  pageProblem.value = null
  const outcome = await getPlaytestSession(sessionId)
  if (!isCurrent(token)) {
    return
  }
  resuming.value = false
  if (outcome.ok) {
    session.value = outcome.data
    // After Try Again, focus waited on the page heading; the table is where the owner resumes.
    if (document.activeElement === document.getElementById('playtest-heading')) {
      void focusTable('table')
    }
    return
  }
  const failed = outcome.problem
  switch (failed.kind) {
    case 'playtest-session-not-found':
      removeHandle()
      showEnded(null)
      return
    case 'principal-changed':
    case 'unauthenticated':
      removeHandle()
      return
    default:
      // Unavailable, network, or unexpected: keep the handle, so a retry can still resume.
      pageProblem.value = failed
      retryPage = () => void resume(sessionId)
  }
}

watch(
  id,
  (deckId) => {
    generation += 1
    reset()
    if (deckId === null) {
      return
    }
    const handle = readHandle()
    if (handle === null) {
      return
    }
    if (handle.deckId.toLowerCase() !== deckId) {
      // A handle for another deck is never resumed here; end that session.
      removeHandle()
      void endPlaytestSession(handle.sessionId)
      return
    }
    void resume(handle.sessionId)
  },
  { immediate: true },
)

// ---- Setup ----

function select(next: string[]): void {
  selection.value = next
  setupNotice.value = null
}

function checkReadiness(): void {
  setupNotice.value = null
  const current = [...selection.value]
  if (checkedSelection.value !== null && sameSelection(checkedSelection.value, current)) {
    void readiness.refetch()
    return
  }
  // A report kept from an earlier check of this selection is not shown as this check's answer.
  queryClient.removeQueries({ queryKey: playtestQueryKeys.readiness(owner.value, id.value ?? '', current), exact: true })
  checkedSelection.value = current
}

/** Back to setup after the session ended, with its opponents still selected so the owner can check again. */
function showEnded(ended: PlaytestSession | null, message = endedMessage): void {
  const opponents = ended === null ? [] : sessionOpponents(ended)
  session.value = null
  selection.value = opponents
  checkedSelection.value = null
  queryClient.removeQueries({ queryKey: playtestQueryKeys.readinessOf(owner.value, id.value ?? '') })
  setupNotice.value = { text: message, tone: 'info' }
  tableNotice.value = null
  void announce(message)
  void focusSetup()
}

/** The start in flight, which a sign-out from this page waits for. */
let startRun: Promise<void> | null = null

async function start(): Promise<void> {
  if (pending.value) {
    return
  }
  const run = runStart()
  startRun = run
  try {
    await run
  } finally {
    if (startRun === run) {
      startRun = null
    }
  }
}

async function runStart(): Promise<void> {
  const deckId = id.value
  if (deckId === null || pending.value) {
    return
  }
  const opponents = [...selection.value]
  const token = generation
  pending.value = true
  setupNotice.value = null
  const outcome = await startPlaytest(deckId, opponents)
  if (!isCurrent(token)) {
    // The owner left while the start was in flight: end what it started, and store nothing.
    if (outcome.ok) {
      await endPlaytestSession(outcome.data.sessionId)
    }
    return
  }
  pending.value = false
  if (outcome.ok) {
    writeHandle({ deckId, sessionId: outcome.data.sessionId })
    session.value = outcome.data
    tableNotice.value = null
    void announce(startedMessage)
    void focusTable('table')
    return
  }
  const failed = outcome.problem
  switch (failed.kind) {
    case 'playtest-not-ready':
      queryClient.setQueryData(playtestQueryKeys.readiness(owner.value, deckId, opponents), {
        ok: true,
        data: failed.readiness,
      })
      checkedSelection.value = opponents
      setupNotice.value = { text: notReadyMessage, tone: 'error' }
      void announce(notReadyMessage)
      // Start is now disabled under the owner's focus; the report says why.
      void nextTick(() => setupView.value?.focusReadiness())
      return
    case 'playtest-capacity':
      showSetupError(capacityMessage(failed.retryAfterSeconds))
      return
    case 'validation':
      showSetupError(failed.errors['opponentDeckIds']?.[0] ?? startFailedMessage)
      return
    case 'decks-unavailable':
      showSetupError(decksUnavailableMessage)
      return
    case 'unavailable':
      showSetupError(catalogUnavailableMessage)
      return
    case 'not-found':
    case 'playtest-unavailable':
      pageProblem.value = failed
      retryPage = () => {
        pageProblem.value = null
        void setup.refetch()
      }
      return
    case 'principal-changed':
      // The session module re-checks the user, announces, and remounts this view.
      removeHandle()
      return
    default:
      showSetupError(startFailedMessage)
  }
}

function showSetupError(text: string): void {
  setupNotice.value = { text, tone: 'error' }
  void announce(text)
}

// ---- Commands ----

async function settleCommand(outcome: ApiOutcome<PlaytestCommandResult>, sent: PlaytestSession, token: number): Promise<void> {
  if (outcome.ok) {
    session.value = outcome.data.session
    const message = stopReasonMessage(outcome.data.stopReason, outcome.data.aiSteps, outcome.data.aiFailureReason)
    tableNotice.value = { text: message, tone: outcome.data.stopReason === 'ai_failed' ? 'error' : 'info' }
    void announce(message)
    void focusTable('actions')
    return
  }
  const failed = outcome.problem
  switch (failed.kind) {
    case 'playtest-session-not-found':
      removeHandle()
      showEnded(sent)
      return
    case 'playtest-stale':
      removeHandle()
      showEnded(sent, staleMessage)
      return
    case 'playtest-state-conflict':
      session.value = failed.current as PlaytestSession
      showTableMessage(conflictMessage, 'info')
      return
    case 'playtest-command-reused':
      showTableMessage(commandReusedMessage, 'error')
      return
    case 'playtest-action-rejected':
      showTableMessage(rejectedMessage(failed.reason), 'error')
      return
    case 'decks-unavailable':
      showTableMessage(decksUnavailableCommandMessage, 'error')
      return
    case 'playtest-unavailable':
      pageProblem.value = failed
      session.value = null
      retryPage = () => {
        const handle = readHandle()
        if (handle !== null) {
          void resume(handle.sessionId)
        } else {
          pageProblem.value = null
        }
      }
      return
    case 'principal-changed':
      removeHandle()
      session.value = null
      return
    case 'network':
      await rereadAfterLostAnswer(sent, token)
      return
    default:
      showTableMessage(commandFailedMessage, 'error')
  }
}

/**
 * The answer was lost, so the command may or may not have applied: read the session again and
 * show where the game stands. Nothing is sent again; the owner chooses the next command.
 */
async function rereadAfterLostAnswer(sent: PlaytestSession, token: number): Promise<void> {
  pending.value = true
  const reread = await getPlaytestSession(sent.sessionId)
  if (!isCurrent(token)) {
    return
  }
  pending.value = false
  if (reread.ok) {
    session.value = reread.data
    showTableMessage(commandUnconfirmedMessage, 'error')
    return
  }
  if (reread.problem.kind === 'playtest-session-not-found') {
    removeHandle()
    showEnded(sent)
    return
  }
  showTableMessage(commandFailedMessage, 'error')
}

function showTableMessage(text: string, tone: Notice['tone']): void {
  tableNotice.value = { text, tone }
  void announce(text)
  void focusTable('actions')
}

async function act(action: PlaytestLegalAction, choices: PlaytestChoices): Promise<void> {
  const current = session.value
  if (current === null || pending.value) {
    return
  }
  const token = generation
  pending.value = true
  tableNotice.value = null
  const outcome = await applyPlaytestAction(current.sessionId, {
    commandId: newCommandId(),
    expectedStateHash: current.stateHash,
    actionId: action.id,
    choices,
  })
  if (!isCurrent(token)) {
    return
  }
  pending.value = false
  await settleCommand(outcome, current, token)
}

async function advance(): Promise<void> {
  const current = session.value
  if (current === null || pending.value) {
    return
  }
  const token = generation
  pending.value = true
  tableNotice.value = null
  const outcome = await advancePlaytestSession(current.sessionId, {
    commandId: newCommandId(),
    expectedStateHash: current.stateHash,
  })
  if (!isCurrent(token)) {
    return
  }
  pending.value = false
  await settleCommand(outcome, current, token)
}

function retry(): void {
  if (retryPage !== null) {
    retryPage()
    return
  }
  void setup.refetch()
}
</script>

<template>
  <section
    ref="page-root"
    class="playtest-page"
    aria-labelledby="playtest-heading"
  >
    <header class="playtest-header">
      <div class="playtest-heading">
        <p class="eyebrow">
          Commander playtest
        </p>
        <h1
          id="playtest-heading"
          tabindex="-1"
        >
          Playtest
        </h1>
        <p
          v-if="deckName"
          class="lede"
        >
          {{ deckName }}
        </p>
      </div>
      <nav
        v-if="id"
        class="playtest-nav"
        aria-label="Playtest navigation"
      >
        <RouterLink
          class="button button-secondary"
          :to="`/decks/${id}`"
        >
          Back to deck
        </RouterLink>
      </nav>
    </header>

    <p
      class="playtest-status"
      role="status"
      aria-live="polite"
    >
      {{ statusText }}
    </p>

    <PlaytestProblem
      v-if="problem"
      :problem="problem.problem"
      :retrying="pageProblem ? resuming : setup.isFetching.value"
      @retry="retry"
    />

    <PlaytestTable
      v-else-if="session"
      ref="table-view"
      :session="session"
      :pending="pending"
      :notice="tableNotice"
      @act="act"
      @advance="advance"
    />

    <PlaytestSetup
      v-else-if="setupData && !resuming"
      ref="setup-view"
      :setup="setupData"
      :selection="selection"
      :checked="readinessEnabled"
      :readiness="readinessOutcome"
      :checking="readiness.isFetching.value"
      :readiness-failed="readinessEnabled && readiness.isError.value"
      :pending="pending"
      :notice="setupNotice"
      @update:selection="select"
      @check="checkReadiness"
      @start="start"
    />
  </section>
</template>

<style scoped>
.playtest-page {
  width: 100%;
  min-width: 0;
}

.playtest-header {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  justify-content: space-between;
  gap: var(--space-lg);
}

.playtest-heading {
  min-width: 0;
}

.playtest-heading .lede {
  overflow-wrap: anywhere;
}

.playtest-status {
  margin: var(--space-lg) 0 0;
  color: var(--muted);
}

.playtest-status:empty {
  position: absolute;
  width: 1px;
  height: 1px;
  overflow: hidden;
  clip-path: inset(50%);
}
</style>
