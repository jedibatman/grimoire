import type { components } from './generated/schema'

export type CatalogState = components['schemas']['CatalogUnavailableStateToken']

/** Why rules support cannot be read: the support manifest's state, or a failed format snapshot build. */
export type RulesSupportUnavailableReason = components['schemas']['CatalogRulesSupportUnavailableReason']

/** Why the collection is unavailable: its shape row is missing, or names another version. */
export type CollectionState = 'absent' | 'incompatible'

/** Why the deck feature is unavailable: its shape row is missing, or names another version. */
export type DecksState = components['schemas']['DecksUnavailableStateToken']

/**
 * Why analytics is unavailable: its shape row is missing (`absent`) or names another version
 * (`incompatible`), or the dashboard's load capture found the collection unavailable
 * (`collection-unavailable`) or failed (`capture-failed`).
 */
export type AnalyticsState = components['schemas']['AnalyticsUnavailableStateToken']

/** Why playtesting is unavailable: its shape row is missing, or names another version. */
export type PlaytestState = 'absent' | 'incompatible'

/** The glossary's rules state: whether a rules edition with text is loaded, and why not. */
export type GlossaryRulesState = components['schemas']['GlossaryRulesStateToken']

/** `T` with every member and array read-only at every depth, so a `readonly()` session ref still fits. */
type Immutable<T> = T extends readonly (infer U)[]
  ? readonly Immutable<U>[]
  : T extends object
    ? { readonly [K in keyof T]: Immutable<T[K]> }
    : T

/** The preview a `deck-import-incomplete` Problem carries, as the import preview answers it. */
export type DeckImportIncompletePreview = Immutable<components['schemas']['DeckImportPreviewResponse']>

/** The preview a `collection-import-incomplete` Problem carries, as the import preview answers it. */
export type CollectionImportIncompletePreview = Immutable<components['schemas']['CollectionImportPreviewResponse']>

/** The readiness report a `playtest-not-ready` Problem carries, as the readiness route answers it. */
export type PlaytestNotReadyReadiness = Immutable<components['schemas']['PlaytestReadinessResponse']>

/** The current session a `playtest-state-conflict` Problem carries, as the session route answers it. */
export type PlaytestConflictSession = Immutable<components['schemas']['PlaytestSessionResponse']>

interface ProblemBase {
  /** HTTP status, or `null` when no HTTP response was received. */
  status: number | null
  title: string | null
  traceId: string | null
}

/** App-owned classification of RFC 9457 Problem Details returned by the API. */
export type ApiProblem =
  /**
   * The catalog cannot be read. `catalogReason` is the server's machine reason, such as
   * `catalog_shape_incompatible` when the database's catalog shape row names another version.
   */
  | (ProblemBase & { kind: 'unavailable'; catalogState: CatalogState; catalogReason: string | null })
  /** Rules support cannot be read (`503`) while the catalog can; `reason` says why. */
  | (ProblemBase & { kind: 'rules-support-unavailable'; reason: RulesSupportUnavailableReason })
  /** The rules support format key names none of the catalog's formats (`404`). */
  | (ProblemBase & { kind: 'catalog-format-not-found' })
  /**
   * The glossary has no mechanic with this identifier (`404`). `rulesState` says whether a rules
   * edition with text is loaded; any state but `available` explains the miss.
   */
  | (ProblemBase & { kind: 'mechanic-not-found'; rulesState: GlossaryRulesState })
  /** The collection cannot be used (`503`); `collectionState` says why. */
  | (ProblemBase & { kind: 'collection-unavailable'; collectionState: CollectionState })
  /** A collection write met a concurrent change and was not applied (`409`); it can be retried. */
  | (ProblemBase & { kind: 'collection-conflict' })
  /** A collection import apply found the file's preview changed since it was shown (`409`). */
  | (ProblemBase & { kind: 'collection-import-stale' })
  /** The rebuilt collection import preview is incomplete (`422`); `preview` says why. */
  | (ProblemBase & { kind: 'collection-import-incomplete'; preview: CollectionImportIncompletePreview })
  /** The deck feature cannot be used (`503`); `decksState` says why. */
  | (ProblemBase & { kind: 'decks-unavailable'; decksState: DecksState })
  /** Analytics cannot be used (`503`); `analyticsState` says why. */
  | (ProblemBase & { kind: 'analytics-unavailable'; analyticsState: AnalyticsState })
  /** An import apply or create-with-import found the deck or catalog changed since the preview (`409`). */
  | (ProblemBase & { kind: 'deck-import-stale' })
  /** A manual deck change met a concurrent change and was not applied (`409`); it can be retried. */
  | (ProblemBase & { kind: 'deck-conflict' })
  /** The rebuilt or create-time import preview is incomplete (`422`); `preview` says why. */
  | (ProblemBase & { kind: 'deck-import-incomplete'; preview: DeckImportIncompletePreview })
  /** An entry or commander that is no longer in the addressed deck (`404`). */
  | (ProblemBase & { kind: 'deck-item-not-found' })
  /** The playtest session is unknown, ended, evicted, or not the caller's (`404`), indistinguishably. */
  | (ProblemBase & { kind: 'playtest-session-not-found' })
  /** The table cannot start (`422`); `readiness` holds the blockers. */
  | (ProblemBase & { kind: 'playtest-not-ready'; readiness: PlaytestNotReadyReadiness })
  /** A selected deck changed since the session started (`409`); `staleDeckIds` names them, sorted. */
  | (ProblemBase & { kind: 'playtest-stale'; staleDeckIds: readonly string[] })
  /** The command named an older state (`409`); `current` is the session as it is now. */
  | (ProblemBase & { kind: 'playtest-state-conflict'; current: PlaytestConflictSession })
  /** The command identifier was already used for a different request (`409`). */
  | (ProblemBase & { kind: 'playtest-command-reused' })
  /** The rules refused the action (`422`); `reason` is a closed rules code, or `nothing_to_advance`. */
  | (ProblemBase & { kind: 'playtest-action-rejected'; reason: string | null })
  /** Too many playtests are running (`503`); `retryAfterSeconds` comes from `Retry-After`. */
  | (ProblemBase & { kind: 'playtest-capacity'; retryAfterSeconds: number | null })
  /** Playtesting cannot be used (`503`); `playtestState` says why. */
  | (ProblemBase & { kind: 'playtest-unavailable'; playtestState: PlaytestState })
  /** The request body was over the server's limit (`413`). */
  | (ProblemBase & { kind: 'payload-too-large' })
  | (ProblemBase & { kind: 'not-found' })
  | (ProblemBase & { kind: 'validation'; errors: Readonly<Record<string, readonly string[]>> })
  | (ProblemBase & { kind: 'unauthenticated' })
  | (ProblemBase & { kind: 'reauthentication-required' })
  /** `retryAfterSeconds` comes from the `Retry-After` header, or `null` when absent or unreadable. */
  | (ProblemBase & { kind: 'rate-limited'; retryAfterSeconds: number | null })
  /** The identity readiness gate is closed (`503`). */
  | (ProblemBase & { kind: 'identity-unavailable' })
  | (ProblemBase & { kind: 'antiforgery' })
  | (ProblemBase & { kind: 'principal-changed' })
  /** A one-time link that is unknown, used, or expired (`400`). */
  | (ProblemBase & { kind: 'invalid-link' })
  /** A password sign-in that failed, for any reason (`401`); not a session expiry. */
  | (ProblemBase & { kind: 'invalid-credentials' })
  /** Unlink refused: the identity is the account's last sign-in method. */
  | (ProblemBase & { kind: 'last-sign-in-method' })
  /**
   * Approval refused without consuming the link: the external identity belongs to another
   * account, or the account already links that provider.
   */
  | (ProblemBase & { kind: 'external-identity-unavailable' })
  | (ProblemBase & { kind: 'unexpected' })
  | (ProblemBase & { kind: 'network'; status: null })

export type ApiOutcome<T> = { ok: true; data: T } | { ok: false; problem: ApiProblem }

export const problemTypes = {
  validation: 'urn:grimoire:problem:validation',
  unauthenticated: 'urn:grimoire:problem:unauthenticated',
  unavailable: 'urn:grimoire:problem:catalog-unavailable',
  notFound: 'urn:grimoire:problem:catalog-card-not-found',
  printNotFound: 'urn:grimoire:problem:catalog-print-not-found',
  rulesSupportUnavailable: 'urn:grimoire:problem:rules-support-unavailable',
  formatNotFound: 'urn:grimoire:problem:catalog-format-not-found',
  mechanicNotFound: 'urn:grimoire:problem:mechanic-not-found',
  collectionUnavailable: 'urn:grimoire:problem:collection-unavailable',
  collectionConflict: 'urn:grimoire:problem:collection-conflict',
  collectionCardNotFound: 'urn:grimoire:problem:collection-card-not-found',
  collectionImportStale: 'urn:grimoire:problem:collection-import-stale',
  collectionImportIncomplete: 'urn:grimoire:problem:collection-import-incomplete',
  reauthenticationRequired: 'urn:grimoire:problem:reauthentication-required',
  rateLimited: 'urn:grimoire:problem:rate-limited',
  identityUnavailable: 'urn:grimoire:problem:identity-unavailable',
  antiforgery: 'urn:grimoire:problem:antiforgery',
  principalChanged: 'urn:grimoire:problem:principal-changed',
  invalidLink: 'urn:grimoire:problem:invalid-link',
  invalidCredentials: 'urn:grimoire:problem:invalid-credentials',
  lastSignInMethod: 'urn:grimoire:problem:last-sign-in-method',
  externalIdentityUnavailable: 'urn:grimoire:problem:external-identity-unavailable',
  externalIdentityNotFound: 'urn:grimoire:problem:external-identity-not-found',
  decksUnavailable: 'urn:grimoire:problem:decks-unavailable',
  deckNotFound: 'urn:grimoire:problem:deck-not-found',
  deckItemNotFound: 'urn:grimoire:problem:deck-item-not-found',
  deckImportStale: 'urn:grimoire:problem:deck-import-stale',
  deckImportIncomplete: 'urn:grimoire:problem:deck-import-incomplete',
  deckConflict: 'urn:grimoire:problem:deck-conflict',
  payloadTooLarge: 'urn:grimoire:problem:payload-too-large',
  analyticsUnavailable: 'urn:grimoire:problem:analytics-unavailable',
  accountNotFound: 'urn:grimoire:problem:account-not-found',
  playtestSessionNotFound: 'urn:grimoire:problem:playtest-session-not-found',
  playtestNotReady: 'urn:grimoire:problem:playtest-not-ready',
  playtestStale: 'urn:grimoire:problem:playtest-stale',
  playtestStateConflict: 'urn:grimoire:problem:playtest-state-conflict',
  playtestCommandReused: 'urn:grimoire:problem:playtest-command-reused',
  playtestActionRejected: 'urn:grimoire:problem:playtest-action-rejected',
  playtestCapacity: 'urn:grimoire:problem:playtest-capacity',
  playtestUnavailable: 'urn:grimoire:problem:playtest-unavailable',
} as const

/** Whole seconds from a `Retry-After` header; an HTTP-date or garbage reads as unknown. */
function retryAfterSeconds(headers: Headers | undefined): number | null {
  const value = headers?.get('Retry-After')?.trim() ?? ''
  return /^\d+$/u.test(value) ? Number(value) : null
}

// Keyed by the generated union so a new contract state fails typecheck until it is handled here.
const catalogStates: Readonly<Record<CatalogState, true>> = {
  absent: true,
  incompatible: true,
  not_ready: true,
}

function isCatalogState(value: string | null): value is CatalogState {
  return value !== null && Object.hasOwn(catalogStates, value)
}

const rulesSupportReasons: Readonly<Record<RulesSupportUnavailableReason, true>> = {
  manifest_missing: true,
  manifest_malformed: true,
  manifest_version_mismatch: true,
  snapshot_failed: true,
}

function isRulesSupportReason(value: string | null): value is RulesSupportUnavailableReason {
  return value !== null && Object.hasOwn(rulesSupportReasons, value)
}

const collectionStates: Readonly<Record<CollectionState, true>> = {
  absent: true,
  incompatible: true,
}

function isCollectionState(value: string | null): value is CollectionState {
  return value !== null && Object.hasOwn(collectionStates, value)
}

const decksStates: Readonly<Record<DecksState, true>> = {
  absent: true,
  incompatible: true,
}

function isDecksState(value: string | null): value is DecksState {
  return value !== null && Object.hasOwn(decksStates, value)
}

const analyticsStates: Readonly<Record<AnalyticsState, true>> = {
  absent: true,
  incompatible: true,
  'collection-unavailable': true,
  'capture-failed': true,
}

function isAnalyticsState(value: string | null): value is AnalyticsState {
  return value !== null && Object.hasOwn(analyticsStates, value)
}

const playtestStates: Readonly<Record<PlaytestState, true>> = {
  absent: true,
  incompatible: true,
}

const glossaryRulesStates: Readonly<Record<GlossaryRulesState, true>> = {
  available: true,
  no_text: true,
  no_ruleset: true,
  unavailable: true,
}

function isGlossaryRulesState(value: string | null): value is GlossaryRulesState {
  return value !== null && Object.hasOwn(glossaryRulesStates, value)
}

function isPlaytestState(value: string | null): value is PlaytestState {
  return value !== null && Object.hasOwn(playtestStates, value)
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

/** Enough of a preview to render it: its rows, issues, summary, and completeness. The server owns the rest. */
function isIncompletePreview(value: unknown): value is DeckImportIncompletePreview {
  return (
    isRecord(value) &&
    Array.isArray(value['rows']) &&
    Array.isArray(value['issues']) &&
    isRecord(value['mutationSummary']) &&
    typeof value['complete'] === 'boolean' &&
    typeof value['mode'] === 'string'
  )
}

/** Enough of a collection import preview to render it: its totals, rows, issues, and completeness. */
function isCollectionImportPreview(value: unknown): value is CollectionImportIncompletePreview {
  return (
    isRecord(value) &&
    typeof value['complete'] === 'boolean' &&
    typeof value['previewFingerprint'] === 'string' &&
    isRecord(value['totals']) &&
    Array.isArray(value['rows']) &&
    Array.isArray(value['issues'])
  )
}

/** Enough of a readiness report to render it: its verdict, blockers, decks, and facts. */
function isReadiness(value: unknown): value is PlaytestNotReadyReadiness {
  return (
    isRecord(value) &&
    typeof value['ready'] === 'boolean' &&
    Array.isArray(value['blockers']) &&
    Array.isArray(value['decks']) &&
    isRecord(value['facts'])
  )
}

/** Enough of a session to re-render the table: its identity, state hash, table, players, actions, and log. */
function isConflictSession(value: unknown): value is PlaytestConflictSession {
  return (
    isRecord(value) &&
    typeof value['sessionId'] === 'string' &&
    typeof value['stateHash'] === 'string' &&
    isRecord(value['table']) &&
    Array.isArray(value['players']) &&
    Array.isArray(value['legalActions']) &&
    Array.isArray(value['actionLog'])
  )
}

function isStringArray(value: unknown): value is readonly string[] {
  return Array.isArray(value) && value.every((item) => typeof item === 'string')
}

/**
 * The playtest Problem types, or `null` for any other. A typed playtest Problem whose required
 * member is unreadable cannot be acted on, so it is unexpected.
 */
function classifyPlaytestProblem(
  type: string | null,
  body: Record<string, unknown>,
  base: ProblemBase,
  headers: Headers | undefined,
): ApiProblem | null {
  switch (type) {
    case problemTypes.playtestSessionNotFound:
      return { ...base, kind: 'playtest-session-not-found' }
    case problemTypes.playtestNotReady: {
      const readiness = body['readiness']
      return isReadiness(readiness) ? { ...base, kind: 'playtest-not-ready', readiness } : { ...base, kind: 'unexpected' }
    }
    case problemTypes.playtestStale: {
      const staleDeckIds = body['staleDeckIds']
      return isStringArray(staleDeckIds) ? { ...base, kind: 'playtest-stale', staleDeckIds } : { ...base, kind: 'unexpected' }
    }
    case problemTypes.playtestStateConflict: {
      const current = body['current']
      return isConflictSession(current) ? { ...base, kind: 'playtest-state-conflict', current } : { ...base, kind: 'unexpected' }
    }
    case problemTypes.playtestCommandReused:
      return { ...base, kind: 'playtest-command-reused' }
    case problemTypes.playtestActionRejected:
      return { ...base, kind: 'playtest-action-rejected', reason: stringMember(body, 'reason') }
    case problemTypes.playtestCapacity:
      return { ...base, kind: 'playtest-capacity', retryAfterSeconds: retryAfterSeconds(headers) }
    case problemTypes.playtestUnavailable: {
      const playtestState = stringMember(body, 'playtestState')
      return isPlaytestState(playtestState) ? { ...base, kind: 'playtest-unavailable', playtestState } : { ...base, kind: 'unexpected' }
    }
    default:
      return null
  }
}

function stringMember(body: Record<string, unknown>, key: string): string | null {
  const value = body[key]
  return typeof value === 'string' && value.length > 0 ? value : null
}

function validationErrors(value: unknown): Record<string, readonly string[]> {
  if (typeof value !== 'object' || value === null) {
    return {}
  }

  const errors: Record<string, readonly string[]> = {}
  for (const [key, messages] of Object.entries(value)) {
    if (Array.isArray(messages)) {
      errors[key] = messages.filter((message): message is string => typeof message === 'string')
    }
  }
  return errors
}

/**
 * Classifies a non-success response. The fixed `type` URN wins; the HTTP status is the fallback so a
 * framework-generated problem (for example a route-constraint 404) still lands in the right state.
 * Bodies that are not Problem Details JSON classify as `unexpected` without leaking their content.
 */
export function classifyProblem(status: number, payload: unknown, headers?: Headers): ApiProblem {
  const body: Record<string, unknown> = isRecord(payload) ? payload : {}
  const base: ProblemBase = {
    status,
    title: stringMember(body, 'title'),
    traceId: stringMember(body, 'traceId'),
  }
  const type = stringMember(body, 'type')
  const catalogState = stringMember(body, 'catalogState')
  const collectionState = stringMember(body, 'collectionState')
  const decksState = stringMember(body, 'decksState')
  const analyticsState = stringMember(body, 'analyticsState')

  // Account problem types come first: the identity gate's 503 is not a catalog state, the
  // antiforgery and invalid-link 400s must not read as validation failures, and the
  // invalid-credentials 401 is a failed password sign-in, not an unauthenticated session.
  switch (type) {
    case problemTypes.identityUnavailable:
      return { ...base, kind: 'identity-unavailable' }
    case problemTypes.antiforgery:
      return { ...base, kind: 'antiforgery' }
    case problemTypes.principalChanged:
      return { ...base, kind: 'principal-changed' }
    case problemTypes.invalidLink:
      return { ...base, kind: 'invalid-link' }
    case problemTypes.invalidCredentials:
      return { ...base, kind: 'invalid-credentials' }
    case problemTypes.lastSignInMethod:
      return { ...base, kind: 'last-sign-in-method' }
    case problemTypes.externalIdentityUnavailable:
      return { ...base, kind: 'external-identity-unavailable' }
    case problemTypes.externalIdentityNotFound:
      return { ...base, kind: 'not-found' }
    case problemTypes.reauthenticationRequired:
      return { ...base, kind: 'reauthentication-required' }
    case problemTypes.rateLimited:
      return { ...base, kind: 'rate-limited', retryAfterSeconds: retryAfterSeconds(headers) }
  }
  if (status === 429) {
    return { ...base, kind: 'rate-limited', retryAfterSeconds: retryAfterSeconds(headers) }
  }
  // Playtest types come before the status fallbacks: their 404, 409, 422, and 503 each carry
  // their own meaning, and a playtest 503 has no catalog, collection, or decks state.
  const playtest = classifyPlaytestProblem(type, body, base, headers)
  if (playtest !== null) {
    return playtest
  }
  // Rules support types by type only: the 503 carries no catalog state, and the 404 is not a
  // missing card. A rules-support-unavailable Problem without a known reason cannot be explained.
  if (type === problemTypes.rulesSupportUnavailable) {
    const reason = stringMember(body, 'reason')
    return isRulesSupportReason(reason) ? { ...base, kind: 'rules-support-unavailable', reason } : { ...base, kind: 'unexpected' }
  }
  if (type === problemTypes.formatNotFound) {
    return { ...base, kind: 'catalog-format-not-found' }
  }
  // A glossary miss by type only: its rules state explains it, so one without a known state cannot.
  if (type === problemTypes.mechanicNotFound) {
    const rulesState = stringMember(body, 'rulesState')
    return isGlossaryRulesState(rulesState) ? { ...base, kind: 'mechanic-not-found', rulesState } : { ...base, kind: 'unexpected' }
  }

  if (
    (type === problemTypes.unavailable || (type === null && status === 503)) &&
    isCatalogState(catalogState)
  ) {
    return { ...base, kind: 'unavailable', catalogState, catalogReason: stringMember(body, 'catalogReason') }
  }
  if (
    (type === problemTypes.collectionUnavailable || (type === null && status === 503)) &&
    isCollectionState(collectionState)
  ) {
    return { ...base, kind: 'collection-unavailable', collectionState }
  }
  if (
    (type === problemTypes.decksUnavailable || (type === null && status === 503)) &&
    isDecksState(decksState)
  ) {
    return { ...base, kind: 'decks-unavailable', decksState }
  }
  if (
    (type === problemTypes.analyticsUnavailable || (type === null && status === 503)) &&
    isAnalyticsState(analyticsState)
  ) {
    return { ...base, kind: 'analytics-unavailable', analyticsState }
  }
  // Only the typed Problems: a bare 409 has no agreed meaning, so it stays unexpected.
  if (type === problemTypes.collectionConflict) {
    return { ...base, kind: 'collection-conflict' }
  }
  if (type === problemTypes.collectionImportStale) {
    return { ...base, kind: 'collection-import-stale' }
  }
  // Like the deck import: an incomplete Problem without a readable preview is unexpected.
  if (type === problemTypes.collectionImportIncomplete) {
    const preview = body['preview']
    return isCollectionImportPreview(preview)
      ? { ...base, kind: 'collection-import-incomplete', preview }
      : { ...base, kind: 'unexpected' }
  }
  if (type === problemTypes.deckConflict) {
    return { ...base, kind: 'deck-conflict' }
  }
  if (type === problemTypes.deckImportStale) {
    return { ...base, kind: 'deck-import-stale' }
  }
  // An incomplete Problem without a readable preview cannot be shown in place, so it is unexpected.
  if (type === problemTypes.deckImportIncomplete) {
    const preview = body['preview']
    return isIncompletePreview(preview) ? { ...base, kind: 'deck-import-incomplete', preview } : { ...base, kind: 'unexpected' }
  }
  if (type === problemTypes.deckItemNotFound) {
    return { ...base, kind: 'deck-item-not-found' }
  }
  // The body limit can answer before any endpoint runs, so a bare 413 is the same Problem.
  if (type === problemTypes.payloadTooLarge || (type === null && status === 413)) {
    return { ...base, kind: 'payload-too-large' }
  }
  if (
    type === problemTypes.notFound ||
    type === problemTypes.printNotFound ||
    type === problemTypes.collectionCardNotFound ||
    type === problemTypes.deckNotFound ||
    // A product-access lookup or update that matches no account.
    type === problemTypes.accountNotFound ||
    (status === 404 &&
      type !== problemTypes.unavailable &&
      type !== problemTypes.collectionUnavailable &&
      type !== problemTypes.decksUnavailable &&
      type !== problemTypes.analyticsUnavailable)
  ) {
    return { ...base, kind: 'not-found' }
  }
  if (type === problemTypes.validation || status === 400) {
    return { ...base, kind: 'validation', errors: validationErrors(body['errors']) }
  }
  if (type === problemTypes.unauthenticated || status === 401) {
    return { ...base, kind: 'unauthenticated' }
  }
  return { ...base, kind: 'unexpected' }
}

/** The request never produced an HTTP response (offline, DNS, connection refused, CORS). */
export const networkProblem: ApiProblem = { kind: 'network', status: null, title: null, traceId: null }

/** A response that claimed success but was not the JSON resource (for example the SPA HTML shell). */
export function unreadableSuccessProblem(status: number | null): ApiProblem {
  return { kind: 'unexpected', status, title: null, traceId: null }
}
