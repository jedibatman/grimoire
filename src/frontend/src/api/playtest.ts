// Every playtest call goes through this module, on the typed transport, with the shapes generated
// from the application OpenAPI document. The session handle travels only in a request path; the
// caller keeps it in the `grimoire:playtest` Session Storage entry, never in a URL it shows.
import { transport } from './client'
import type { components } from './generated/schema'
import { settle, type RequestOptions } from './outcome'
import { unreadableSuccessProblem, type ApiOutcome } from './problem'

type Schemas = components['schemas']

export type PlaytestSetup = Schemas['PlaytestSetupResponse']
export type PlaytestDeckSummary = Schemas['PlaytestDeckSummaryResponse']
export type PlaytestReadiness = Schemas['PlaytestReadinessResponse']
export type PlaytestBlocker = Schemas['PlaytestBlockerResponse']
export type PlaytestDeckReadiness = Schemas['PlaytestDeckReadinessResponse']
export type PlaytestReadinessFacts = Schemas['PlaytestReadinessFactsResponse']
export type PlaytestSession = Schemas['PlaytestSessionResponse']
export type PlaytestTable = Schemas['PlaytestTableResponse']
export type PlaytestPlayer = Schemas['PlaytestPlayerResponse']
export type PlaytestObject = Schemas['PlaytestObjectResponse']
export type PlaytestPermanent = Schemas['PlaytestPermanentResponse']
export type PlaytestStackItem = Schemas['PlaytestStackItemResponse']
export type PlaytestLegalAction = Schemas['PlaytestLegalActionResponse']
export type PlaytestActionInput = Schemas['PlaytestActionInputResponse']
export type PlaytestInputOption = Schemas['PlaytestInputOptionResponse']
export type PlaytestActionLogEntry = Schemas['PlaytestActionLogEntryResponse']
export type PlaytestCommandResult = Schemas['PlaytestCommandResponse']

/** The `choices` members a published input can carry; only the declared ones are ever sent. */
export type PlaytestChoiceKey =
  | 'targetObjectId'
  | 'targetPlayerId'
  | 'scryBottom'
  | 'payLife'
  | 'xValue'
  | 'manaColor'
  | 'revealCardId'
  | 'libraryCardId'
  | 'attackers'
  | 'blockers'
  | 'objectIds'

type PlaytestChoicesBody = NonNullable<Schemas['PlaytestActionRequestBody']['choices']>

/** One attack row, as a declare-attackers option publishes it: an attacker and the player it attacks. */
export type PlaytestAttackRow = NonNullable<PlaytestChoicesBody['attackers']>[number]

/** One block row, as a declare-blockers option publishes it: a blocker and the attacker it blocks. */
export type PlaytestBlockRow = NonNullable<PlaytestChoicesBody['blockers']>[number]

/**
 * A published option's value: one value; for attackers and blockers, the chosen rows; for the
 * bottom-of-hand choice, the chosen card identifiers.
 */
export type PlaytestChoiceValue = string | boolean | number | (PlaytestAttackRow | PlaytestBlockRow)[] | string[]

/** The browser's choices for one action: the declared keys only, each with published option values. */
export type PlaytestChoices = Partial<Record<PlaytestChoiceKey, PlaytestChoiceValue>>

/**
 * One action command. Every press mints a fresh `commandId`; nothing is retried automatically,
 * and after a lost answer the page reads the session again instead of resending.
 */
export interface PlaytestActionCommand {
  commandId: string
  expectedStateHash: string
  actionId: string
  choices?: PlaytestChoices
}

/** One continue command, after a `budget_exhausted` stop. */
export interface PlaytestAdvanceCommand {
  commandId: string
  expectedStateHash: string
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

/** A JSON success body of the expected shape, else an unreadable success. */
async function shaped<T>(pending: Promise<ApiOutcome<T>>, isShape: (body: unknown) => boolean, status = 200): Promise<ApiOutcome<T>> {
  const outcome = await pending
  if (!outcome.ok || isShape(outcome.data)) {
    return outcome
  }
  return { ok: false, problem: unreadableSuccessProblem(status) }
}

const isSetup = (body: unknown) =>
  isRecord(body) && isRecord(body['deck']) && typeof body['supported'] === 'boolean' && Array.isArray(body['opponentCandidates'])

const isReadiness = (body: unknown) =>
  isRecord(body) &&
  typeof body['ready'] === 'boolean' &&
  Array.isArray(body['blockers']) &&
  Array.isArray(body['decks']) &&
  isRecord(body['facts'])

/** Enough of a session to render the table: its handle, state hash, table, seats, actions, and log. */
export function isPlaytestSession(body: unknown): body is PlaytestSession {
  return (
    isRecord(body) &&
    typeof body['sessionId'] === 'string' &&
    typeof body['stateHash'] === 'string' &&
    isRecord(body['table']) &&
    Array.isArray(body['players']) &&
    Array.isArray(body['legalActions']) &&
    Array.isArray(body['actionLog'])
  )
}

const isCommandResult = (body: unknown) =>
  isRecord(body) && isPlaytestSession(body['session']) && typeof body['aiSteps'] === 'number' && typeof body['replayed'] === 'boolean'

/** The deck's playtest setup: whether it is supported, and the owner's other decks as opponents. */
export function getPlaytestSetup(deckId: string, options: RequestOptions = {}): Promise<ApiOutcome<PlaytestSetup>> {
  return shaped(
    settle(
      () => transport.GET('/app-api/playtests/decks/{deckId}', { params: { path: { deckId } }, ...options }),
      options.signal,
    ),
    isSetup,
  )
}

/** Checks a four-seat table without starting it; the opponents are seats `p2` to `p4`, in order. */
export function checkPlaytestReadiness(
  deckId: string,
  opponentDeckIds: readonly string[],
  options: RequestOptions = {},
): Promise<ApiOutcome<PlaytestReadiness>> {
  return shaped(
    settle(
      () =>
        transport.POST('/app-api/playtests/decks/{deckId}/readiness', {
          params: { path: { deckId } },
          body: { opponentDeckIds: [...opponentDeckIds] },
          ...options,
        }),
      options.signal,
    ),
    isReadiness,
  )
}

/** Starts a playtest; a blocked table answers `playtest-not-ready` with its readiness. */
export function startPlaytest(
  deckId: string,
  opponentDeckIds: readonly string[],
  options: RequestOptions = {},
): Promise<ApiOutcome<PlaytestSession>> {
  return shaped(
    settle(
      () =>
        transport.POST('/app-api/playtests/decks/{deckId}/sessions', {
          params: { path: { deckId } },
          body: { opponentDeckIds: [...opponentDeckIds] },
          ...options,
        }),
      options.signal,
    ),
    isPlaytestSession,
    201,
  )
}

/** Reads the current table of a live session. */
export function getPlaytestSession(sessionId: string, options: RequestOptions = {}): Promise<ApiOutcome<PlaytestSession>> {
  return shaped(
    settle(
      () => transport.GET('/app-api/playtests/sessions/{sessionId}', { params: { path: { sessionId } }, ...options }),
      options.signal,
    ),
    isPlaytestSession,
  )
}

/**
 * Takes one of `p1`'s legal actions. Only the choices the action declares are sent, and none at
 * all when it declares none: the server answers any other key as `unexpected_action_args`.
 */
export function applyPlaytestAction(
  sessionId: string,
  command: PlaytestActionCommand,
  options: RequestOptions = {},
): Promise<ApiOutcome<PlaytestCommandResult>> {
  const choices = command.choices !== undefined && Object.keys(command.choices).length > 0 ? { ...command.choices } : undefined
  const body = {
    commandId: command.commandId,
    expectedStateHash: command.expectedStateHash,
    actionId: command.actionId,
    ...(choices === undefined ? {} : { choices }),
  } as Schemas['PlaytestActionRequestBody']
  return shaped(
    settle(
      () =>
        transport.POST('/app-api/playtests/sessions/{sessionId}/actions', {
          params: { path: { sessionId } },
          body,
          ...options,
        }),
      options.signal,
    ),
    isCommandResult,
  )
}

/** Lets the AI seats continue after a `budget_exhausted` stop. */
export function advancePlaytestSession(
  sessionId: string,
  command: PlaytestAdvanceCommand,
  options: RequestOptions = {},
): Promise<ApiOutcome<PlaytestCommandResult>> {
  return shaped(
    settle(
      () =>
        transport.POST('/app-api/playtests/sessions/{sessionId}/advance', {
          params: { path: { sessionId } },
          body: { commandId: command.commandId, expectedStateHash: command.expectedStateHash },
          ...options,
        }),
      options.signal,
    ),
    isCommandResult,
  )
}

/** Ends a session. An unknown or ended one answers `playtest-session-not-found`. */
export function endPlaytestSession(sessionId: string, options: RequestOptions = {}): Promise<ApiOutcome<void>> {
  return settle(
    () => transport.DELETE('/app-api/playtests/sessions/{sessionId}', { params: { path: { sessionId } }, ...options }),
    options.signal,
    { expectBody: false },
  )
}

/** A fresh command identifier, minted for each press; never reused. */
export function newCommandId(): string {
  return globalThis.crypto.randomUUID()
}
