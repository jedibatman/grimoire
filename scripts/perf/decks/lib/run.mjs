// The deck performance run's lifecycle: check the fresh user has no decks, create and check the
// fixture decks, check both preview lists, measure the workloads, then delete every deck it
// recorded. Pure apart from the injected `send` and clock; unit-tested in ../decks-perf.test.mjs.
//
// `state` is `{ decks, cleanup, inFlight }`, shared with perf.mjs's signal handlers: `decks`
// maps a role to a deck id the moment its create answers 201, `cleanup` collects one result
// per delete, and `inFlight` holds deletes still running. A deck is removed from `decks`
// before its delete is sent, so the run's own cleanup and a signal's never delete it twice.
import { fixtureDecks, previewProblems, workspaceProblems } from './fixture.mjs'
import { DECKS_PREFIX, IMPORT_MODE, measureWorkload, PREVIEW_LISTS } from './workloads.mjs'

/** A fresh lifecycle state. */
export function createState() {
  return { decks: {}, cleanup: [], inFlight: new Set() }
}

/**
 * Deletes every deck still recorded in `state.decks`, appending
 * `{ role, status, deleted, error? }` to `state.cleanup` for each, and returns those results.
 */
export async function cleanupDecks(send, state) {
  const results = []
  // Claim one deck at a time from the live map, never a snapshot, so a concurrent cleanup
  // (the run's own and a signal's) never sends a second delete for the same deck.
  for (let role = Object.keys(state.decks)[0]; role !== undefined; role = Object.keys(state.decks)[0]) {
    const id = state.decks[role]
    delete state.decks[role]
    const attempt = (async () => {
      try {
        const response = await send({ method: 'DELETE', path: `${DECKS_PREFIX}/${id}` })
        return { role, status: response.status, deleted: response.status === 204 }
      } catch (error) {
        return { role, status: null, deleted: false, error: String(error.cause?.code ?? error.message) }
      }
    })()
    state.inFlight.add(attempt)
    const result = await attempt
    state.inFlight.delete(attempt)
    state.cleanup.push(result)
    results.push(result)
  }
  return results
}

/** Deletes what is left and waits for deletes already running, as a signal handler must. */
export async function cleanupAfterSignal(send, state) {
  const running = [...state.inFlight]
  await cleanupDecks(send, state)
  await Promise.allSettled(running)
}

/** True when some delete did not answer 204. */
export function cleanupFailed(state) {
  return state.cleanup.some((result) => !result.deleted)
}

/**
 * Runs the whole measured part of a run and fills `report.fixture`, `report.workloads`, and
 * `report.cleanup` (the shared `state.cleanup`).
 * `onRecord(record)` sees each workload record as it is made. Whatever fails, every recorded
 * deck is deleted unless `keepFixture`; the failure is then rethrown.
 */
export async function runDeckPerf({ plan, workloads, lists, send, now = () => performance.now(), label, keepFixture = false, state = createState(), report, onRecord = () => {} }) {
  report.fixtureKept = keepFixture
  report.cleanup = state.cleanup
  try {
    const listed = await send({ method: 'GET', path: DECKS_PREFIX })
    if (listed.status !== 200 || !Array.isArray(listed.body?.decks) || listed.body.decks.length !== 0) {
      throw new Error(`GET ${DECKS_PREFIX} answered ${String(listed.status)}; expected 200 and no decks for the fresh user.`)
    }

    let entryIds = []
    for (const { role, body } of fixtureDecks(lists, label)) {
      const created = await send({ method: 'POST', path: DECKS_PREFIX, body: JSON.stringify(body) })
      if (typeof created.body?.deck?.id === 'string' && created.status === 201) {
        state.decks[role] = created.body.deck.id
      } else {
        throw new Error(`Creating the ${role} deck answered ${String(created.status)} ${JSON.stringify(created.body?.type ?? null)}.`)
      }
      const found = workspaceProblems(created.body, role === 'apply' ? lists.shortA : lists.workspace)
      if (found.length > 0) {
        throw new Error(`The ${role} deck does not match its list: ${found.join('; ')}.`)
      }
      if (role === 'entries') {
        entryIds = created.body.entries.map((entry) => entry.id)
      }
    }

    for (const [name, key] of Object.entries(PREVIEW_LISTS)) {
      const preview = await send({
        method: 'POST',
        path: `${DECKS_PREFIX}/${state.decks.workspace}/import/preview`,
        body: JSON.stringify({ mode: IMPORT_MODE, text: lists[key].text }),
      })
      const found = preview.status === 200 ? previewProblems(preview.body, lists[key]) : [`HTTP ${String(preview.status)}`]
      if (found.length > 0) {
        throw new Error(`The ${name} list's preview is not usable: ${found.join('; ')}.`)
      }
    }
    report.fixture = {
      workspaceDeck: { commanders: 1, entries: lists.workspace.cards.length },
      lists: Object.fromEntries(Object.entries(lists).map(([key, list]) => [key, { lines: list.lines, cards: list.cards.length + 1 }])),
    }

    const dataset = { decks: { ...state.decks }, entryIds, lists }
    for (const workload of workloads) {
      const record = await measureWorkload({ workload, dataset, plan, send, now })
      report.workloads.push(record)
      onRecord(record)
    }
    return report
  } finally {
    if (!keepFixture) {
      await cleanupDecks(send, state)
    }
  }
}
