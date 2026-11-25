// Every administrator call goes through this module, on the typed transport, with the shapes
// generated from the application OpenAPI document.
import { transport } from './client'
import type { components } from './generated/schema'
import { settle, type RequestOptions } from './outcome'
import { unreadableSuccessProblem, type ApiProblem } from './problem'

type Schemas = components['schemas']

export type AdminCatalogJobSummary = Schemas['AdminCatalogJobSummary']
export type AdminConsole = Schemas['AdminConsole']
/** The console's section envelopes: the section, or `degraded: true` with `value: null`. */
export type AdminConsoleRefreshHealthSection = Schemas['AdminConsoleRefreshHealthSection']
export type AdminConsoleCardDataSection = Schemas['AdminConsoleCardDataSection']
export type AdminConsolePricingSection = Schemas['AdminConsolePricingSection']
/** The sections themselves. */
export type AdminRefreshHealth = Schemas['AdminRefreshHealth']
export type AdminCardDataSection = Schemas['AdminCardDataSection']
export type AdminPricingSection = Schemas['AdminPricingSection']
export type AdminRefreshDomainSummary = Schemas['AdminRefreshDomainSummary']
export type AdminRefreshQueueState = Schemas['AdminRefreshQueueState']
export type AdminSnapshotFreshness = Schemas['AdminSnapshotFreshness']
export type AdminPricingFreshness = Schemas['AdminPricingFreshness']
export type AdminPricingAttempt = Schemas['AdminPricingAttempt']
export type AdminSignalEvidence = Schemas['AdminSignalEvidence']
export type AdminSignalEvidenceSection = Schemas['AdminSignalEvidenceSection']

/**
 * An import to queue. The document marks `force` required because it defaults to `false`; a
 * caller may leave it out, and the adapter then sends that default.
 */
export type AdminCatalogImport = Omit<Schemas['AdminCatalogImportRequest'], 'force'> &
  Partial<Pick<Schemas['AdminCatalogImportRequest'], 'force'>>

/** The validation `errors` keys the import answers with; the document types `errors` as a plain map. */
export type AdminImportField = 'sourceKind' | 'fromFile' | 'setsFromFile'

/** The Problem Details types only the admin routes answer with. */
export const adminProblemTypes = {
  forbidden: 'urn:grimoire:problem:forbidden',
  jobIneligible: 'urn:grimoire:problem:job-ineligible',
  jobNotFound: 'urn:grimoire:problem:job-not-found',
  catalogNotReady: 'urn:grimoire:problem:catalog-not-ready',
  payloadTooLarge: 'urn:grimoire:problem:payload-too-large',
} as const

type ProblemBase = Pick<ApiProblem, 'status' | 'title' | 'traceId'>

/**
 * An admin call's problem: the shared classification, or one of the admin Problem types. Each
 * admin kind comes from the Problem `type` alone, never from the status, because `409` also
 * answers `principal-changed` (which the transport reports to session handling).
 */
export type AdminProblem =
  | ApiProblem
  /** Signed in, but not (or no longer) an administrator. */
  | (ProblemBase & { kind: 'forbidden' })
  /**
   * Retry or cancel did not apply; `job` is the job's current summary, or `null` when the answer
   * carried no usable one (the document marks it optional).
   */
  | (ProblemBase & { kind: 'job-ineligible'; job: AdminCatalogJobSummary | null })
  /** A missing job, or one that is not a catalog or pricing refresh. */
  | (ProblemBase & { kind: 'job-not-found' })
  /** Pricing cannot be queued before a completed catalog import. */
  | (ProblemBase & { kind: 'catalog-not-ready' })
  /** The import body was over the server's limit (`413`): in practice, file paths that are too long. */
  | (ProblemBase & { kind: 'payload-too-large' })

export type AdminOutcome<T> = { ok: true; data: T } | { ok: false; problem: AdminProblem }

interface TransportResult<T> {
  data?: T
  error?: unknown
  response: Response
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

/** Enough of a job summary to name it and its state; the server owns the rest. */
function isJobSummary(value: unknown): value is AdminCatalogJobSummary {
  return (
    isRecord(value) &&
    typeof value['id'] === 'number' &&
    typeof value['state'] === 'string' &&
    typeof value['stateLabel'] === 'string' &&
    typeof value['operationLabel'] === 'string'
  )
}

function isSection(value: unknown): boolean {
  // A degraded section has no value; a loaded one must have an object.
  return isRecord(value) && (value['degraded'] === true || (value['degraded'] === false && isRecord(value['value'])))
}

function isConsole(value: unknown): value is AdminConsole {
  return isRecord(value) && isSection(value['refreshHealth']) && isSection(value['cardData']) && isSection(value['pricing'])
}

function adminProblem(payload: unknown, shared: ApiProblem): AdminProblem {
  const body = isRecord(payload) ? payload : {}
  const base: ProblemBase = { status: shared.status, title: shared.title, traceId: shared.traceId }
  switch (body['type']) {
    case adminProblemTypes.forbidden:
      return { ...base, kind: 'forbidden' }
    case adminProblemTypes.jobIneligible: {
      // `AdminJobIneligibleProblem.job` is optional in the document; without a usable job the
      // action still did not apply, but the answer cannot say what the job is now.
      const job = body['job']
      return { ...base, kind: 'job-ineligible', job: isJobSummary(job) ? job : null }
    }
    case adminProblemTypes.jobNotFound:
      return { ...base, kind: 'job-not-found' }
    case adminProblemTypes.catalogNotReady:
      return { ...base, kind: 'catalog-not-ready' }
    case adminProblemTypes.payloadTooLarge:
      return { ...base, kind: 'payload-too-large' }
    default:
      return shared
  }
}

/**
 * The shared outcome rules (`settle`), with the admin Problem types classified from the error
 * body and the success body checked by `readable`.
 */
export async function settleAdmin<T>(
  call: () => Promise<TransportResult<T>>,
  signal: AbortSignal | undefined,
  readable: (data: unknown) => data is T,
): Promise<AdminOutcome<T>> {
  let raw: TransportResult<T> | undefined
  const outcome = await settle(async () => (raw = await call()), signal)
  if (outcome.ok) {
    return readable(outcome.data) ? outcome : { ok: false, problem: unreadableSuccessProblem(raw?.response.status ?? null) }
  }
  return { ok: false, problem: adminProblem(raw?.error, outcome.problem) }
}

function jobParams(id: string) {
  return { path: { id } }
}

/** Runs the stale scan and reads the console sections (a `POST`, because the scan writes). */
export function loadAdminConsole(options: RequestOptions = {}): Promise<AdminOutcome<AdminConsole>> {
  return settleAdmin(() => transport.POST('/app-api/admin/operations/console', { ...options }), options.signal, isConsole)
}

/** Reads one catalog or pricing job; any other kind or a missing id is `job-not-found`. */
export function getAdminJob(id: string, options: RequestOptions = {}): Promise<AdminOutcome<AdminCatalogJobSummary>> {
  return settleAdmin(
    () => transport.GET('/app-api/admin/operations/jobs/{id}', { params: jobParams(id), ...options }),
    options.signal,
    isJobSummary,
  )
}

/**
 * Queues a snapshot, seed, or local snapshot import. Field errors come back as `validation`, and
 * a body over the server's limit as `payload-too-large`.
 */
export function enqueueCatalogImport(
  request: AdminCatalogImport,
  options: RequestOptions = {},
): Promise<AdminOutcome<AdminCatalogJobSummary>> {
  const body: Schemas['AdminCatalogImportRequest'] = { ...request, force: request.force ?? false }
  return settleAdmin(() => transport.POST('/app-api/admin/catalog/mtg/import', { body, ...options }), options.signal, isJobSummary)
}

/** Queues a pricing refresh; `catalog-not-ready` before a completed catalog import. */
export function enqueuePricingRefresh(options: RequestOptions = {}): Promise<AdminOutcome<AdminCatalogJobSummary>> {
  return settleAdmin(() => transport.POST('/app-api/admin/catalog/mtg/pricing-refresh', { ...options }), options.signal, isJobSummary)
}

/** Retries a retryable or discarded job; otherwise `job-ineligible`, with its current summary when known. */
export function retryAdminJob(id: string, options: RequestOptions = {}): Promise<AdminOutcome<AdminCatalogJobSummary>> {
  return settleAdmin(
    () => transport.POST('/app-api/admin/operations/jobs/{id}/retry', { params: jobParams(id), ...options }),
    options.signal,
    isJobSummary,
  )
}

/** Cancels a queued or scheduled job; otherwise `job-ineligible`, with its current summary when known. */
export function cancelAdminJob(id: string, options: RequestOptions = {}): Promise<AdminOutcome<AdminCatalogJobSummary>> {
  return settleAdmin(
    () => transport.POST('/app-api/admin/operations/jobs/{id}/cancel', { params: jobParams(id), ...options }),
    options.signal,
    isJobSummary,
  )
}
