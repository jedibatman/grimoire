import type {
  AdminCatalogJobSummary,
  AdminPricingAttempt,
  AdminPricingFreshness,
  AdminRefreshDomainSummary,
  AdminRefreshQueueState,
  AdminSignalEvidence,
  AdminSnapshotFreshness,
} from '@/api'

// Console and job-detail copy, ported from the Phoenix operator console
// (`GrimoireWeb.AdminLive.Index` and `.Show`). Instants show in UTC, as the Phoenix job page does.

/** `2026-11-21 09:30:00Z`, or an em dash when there is no instant. */
export function formatInstant(value: string | null | undefined): string {
  if (!value) {
    return '—'
  }
  const instant = new Date(value)
  if (Number.isNaN(instant.getTime())) {
    return '—'
  }
  return `${instant.toISOString().slice(0, 19).replace('T', ' ')}Z`
}

/** Elixir `String.capitalize/1`: the first letter upper case, the rest lower case. */
export function capitalize(value: string): string {
  return value.charAt(0).toUpperCase() + value.slice(1).toLowerCase()
}

/** The trimmed text, or `null` when it is blank. */
export function presentText(value: string | null | undefined): string | null {
  const trimmed = value?.trim() ?? ''
  return trimmed === '' ? null : trimmed
}

/**
 * The text as user-perceived characters (grapheme clusters), as Elixir's `String.length/1` and
 * `String.slice/3` count them, so an emoji or an accented letter is never split. Without
 * `Intl.Segmenter`, code points are the nearest fallback.
 */
function graphemes(text: string): string[] {
  const segmenter = graphemeSegmenter()
  return segmenter === null ? Array.from(text) : Array.from(segmenter.segment(text), (part) => part.segment)
}

let segmenterCache: Intl.Segmenter | null | undefined
function graphemeSegmenter(): Intl.Segmenter | null {
  // Read through `globalThis`, because the type library declares `Intl.Segmenter` everywhere.
  const Segmenter = (globalThis.Intl as Partial<typeof Intl> | undefined)?.Segmenter
  segmenterCache ??= Segmenter === undefined ? null : new Segmenter(undefined, { granularity: 'grapheme' })
  return segmenterCache
}

/** Phoenix `truncate_copy/2`: trimmed, and cut to `maxLength` characters with an ellipsis. */
export function truncate(copy: string, maxLength: number): string {
  const normalized = copy.trim()
  const characters = graphemes(normalized)
  return characters.length > maxLength ? `${characters.slice(0, maxLength - 1).join('')}…` : normalized
}

export function freshnessLabel(status: string): string {
  switch (status) {
    case 'fresh':
      return 'Fresh'
    case 'stale':
      return 'Stale'
    case 'missing':
      return 'Missing'
    default:
      return 'Unknown'
  }
}

/** Phoenix `JobSummary.activity_at/1`: the latest finish, else the latest start, else the insert. */
export function activityAt(job: AdminCatalogJobSummary): string | null {
  return (
    job.pricingRefreshFinishedAt ??
    job.importFinishedAt ??
    job.completedAt ??
    job.discardedAt ??
    job.cancelledAt ??
    job.pricingRefreshStartedAt ??
    job.importStartedAt ??
    job.attemptedAt ??
    job.scheduledAt ??
    job.insertedAt
  )
}

/** Retry applies to retryable or discarded jobs; cancel to queued or scheduled ones. */
export function canRetry(job: AdminCatalogJobSummary): boolean {
  return job.state === 'retryable' || job.state === 'discarded'
}

export function canCancel(job: AdminCatalogJobSummary): boolean {
  return job.state === 'available' || job.state === 'scheduled'
}

export function isPricingJob(job: AdminCatalogJobSummary): boolean {
  return job.operation === 'pricing_refresh'
}

/** The state tone a badge uses. */
export function stateTone(state: string): 'success' | 'info' | 'warning' | 'danger' | 'neutral' {
  switch (state) {
    case 'completed':
      return 'success'
    case 'available':
    case 'scheduled':
    case 'executing':
      return 'info'
    case 'retryable':
    case 'cancelled':
      return 'warning'
    case 'discarded':
      return 'danger'
    default:
      return 'neutral'
  }
}

export function freshnessTone(status: string): 'success' | 'warning' | 'neutral' {
  return status === 'fresh' ? 'success' : status === 'stale' ? 'warning' : 'neutral'
}

// Refresh health.

export function refreshHealthSuccessCopy(summary: AdminRefreshDomainSummary): string {
  const label = summary.refreshLabel.toLowerCase()
  if (summary.latestSuccessAt === null) {
    return `No successful ${label} has completed yet.`
  }
  const status = summary.latestSuccessRecordStatus === 'skipped' ? ' recorded a skipped run ' : ' completed '
  const source =
    summary.latestSuccessSourceUpdatedAt === null
      ? '.'
      : ` using source data updated ${formatInstant(summary.latestSuccessSourceUpdatedAt)}.`
  return `Latest successful ${label}${status}${formatInstant(summary.latestSuccessAt)}${source}`
}

export function openFailureCopy(count: number): string {
  if (count === 0) {
    return 'No open failures.'
  }
  return count === 1 ? '1 open failure needs operator attention.' : `${String(count)} open failures need operator attention.`
}

export function queueCopy(queue: AdminRefreshQueueState): string {
  if (queue.activeCount === 0) {
    return 'Idle'
  }
  return [
    queue.queuedCount > 0 ? `${String(queue.queuedCount)} queued` : null,
    queue.scheduledCount > 0 ? `${String(queue.scheduledCount)} scheduled` : null,
    queue.runningCount > 0 ? `${String(queue.runningCount)} running` : null,
  ]
    .filter((segment) => segment !== null)
    .join(' • ')
}

export function failureDetailCopy(job: AdminCatalogJobSummary): string {
  const at = activityAt(job)
  const error = presentText(job.lastError)
  return `${[
    `${job.operationLabel} is ${job.stateLabel.toLowerCase()}`,
    at === null ? null : `as of ${formatInstant(at)}`,
    error === null ? null : truncate(error, 140),
  ]
    .filter((segment) => segment !== null)
    .join('. ')}.`
}

export function moreFailuresCopy(hidden: number): string {
  return `+ ${String(hidden)} more open ${hidden === 1 ? 'failure' : 'failures'} not shown.`
}

// Pricing.

export function pricingEnqueueCopy(catalogReady: boolean): string {
  return catalogReady
    ? 'Queues the MTG pricing-only worker. If one is already queued or running, the existing persisted job is reused.'
    : 'Complete a catalog refresh before queuing pricing-only work.'
}

export const pricingUnavailableCopy =
  'Pricing freshness state is unavailable right now. Retry after the admin page reloads.'

export function pricingStatusCopy(freshness: AdminPricingFreshness, latest: AdminPricingAttempt | null): string {
  switch (freshness.status) {
    case 'fresh':
      return 'User-facing MTG value surfaces are inside the daily freshness window.'
    case 'stale':
      return `User-facing MTG value surfaces are currently stale. The last successful pricing refresh finished ${formatInstant(freshness.lastRefreshedAt)}.`
    default:
      return latest?.status === 'failed'
        ? `No successful pricing refresh has completed yet. The latest attempt failed ${formatInstant(latest.finishedAt ?? latest.startedAt)}.`
        : 'No successful pricing refresh has completed yet.'
  }
}

export function pricingRefreshStatusCopy(status: string | null): string {
  return status === null ? 'No audit row yet' : capitalize(status)
}

export function importStatusCopy(status: string | null): string {
  return status === null ? 'No linked import yet' : capitalize(status)
}

export function pricingJobPrintCopy(job: AdminCatalogJobSummary): string {
  const count = (value: number | null) => String(value ?? 0)
  return `${count(job.pricingRefreshUpdatedPrintCount)} updated • ${count(job.pricingRefreshMatchedPrintCount)} matched • ${count(job.pricingRefreshMissingPrintCount)} missing`
}

export function pricingJobActivityAt(job: AdminCatalogJobSummary): string | null {
  return job.pricingRefreshFinishedAt ?? job.pricingRefreshStartedAt ?? job.completedAt ?? job.attemptedAt ?? job.insertedAt
}

// Card data.

export function snapshotStatusCopy(freshness: AdminSnapshotFreshness, latest: AdminCatalogJobSummary | null): string {
  switch (freshness.status) {
    case 'fresh':
      return 'The broader MTG catalog is inside the weekly snapshot window.'
    case 'stale':
      return `The broader MTG catalog snapshot is stale. The last successful snapshot refresh finished ${formatInstant(freshness.lastRefreshedAt)}.`
    default: {
      if (latest === null) {
        return 'No successful snapshot refresh has completed yet.'
      }
      const at =
        latest.completedAt ?? latest.discardedAt ?? latest.cancelledAt ?? latest.attemptedAt ?? latest.scheduledAt ?? latest.insertedAt
      return `No successful snapshot refresh has completed yet. The latest snapshot job is ${latest.stateLabel.toLowerCase()}${at === null ? '.' : ` as of ${formatInstant(at)}.`}`
    }
  }
}

// Smart-signal evidence.

const decisionLabels: Readonly<Record<string, string>> = {
  queue: 'Queued',
  reuse: 'Reused',
  skip: 'Skipped',
  failed: 'Failed',
}

/** An unknown decision reads as unavailable, as Phoenix treats malformed evidence. */
export function decisionLabel(decision: string): string {
  return decisionLabels[decision] ?? 'Unavailable'
}

export function decisionTone(decision: string): 'info' | 'neutral' | 'danger' | 'warning' {
  switch (decision) {
    case 'queue':
      return 'info'
    case 'reuse':
    case 'skip':
      return 'neutral'
    case 'failed':
      return 'danger'
    default:
      return 'warning'
  }
}

function humanize(value: string): string {
  return value
    .replaceAll('_', ' ')
    .split(' ')
    .filter((word) => word !== '')
    .map(capitalize)
    .join(' ')
}

function signalKeyLabel(key: string): string {
  switch (key) {
    case 'bulk_metadata_updated':
      return 'default_cards metadata'
    case 'released_set_delta':
    case 'released_standard_family_delta':
      return 'released /sets'
    default:
      return humanize(key)
  }
}

export function signalKeysCopy(evaluation: AdminSignalEvidence): string {
  if (decisionLabels[evaluation.decision] === undefined) {
    return 'Signal keys unavailable'
  }
  return evaluation.signalKeys.length === 0 ? 'No queue-worthy signals' : evaluation.signalKeys.map(signalKeyLabel).join(' • ')
}

export function observedBulkCopy(evaluation: AdminSignalEvidence): string {
  const size = evaluation.observedBulkSize
  const segments = [
    evaluation.observedBulkUpdatedAt === null ? null : `Updated ${formatInstant(evaluation.observedBulkUpdatedAt)}`,
    size === null ? null : size === 1 ? '1 byte' : `${String(size)} bytes`,
  ].filter((segment) => segment !== null)
  return segments.length === 0 ? 'No bulk metadata was recorded.' : segments.join(' • ')
}

export function observedSetsCopy(evaluation: AdminSignalEvidence): string {
  const codes = evaluation.observedSetCodes
  const segments = [
    codes.length > 0 ? `Delta ${codes.join(', ')}` : null,
    evaluation.observedSetsUpdatedAt === null ? null : `Checked ${formatInstant(evaluation.observedSetsUpdatedAt)}`,
  ].filter((segment) => segment !== null)
  if (segments.length === 0) {
    return 'No released set delta was recorded.'
  }
  return segments.length === 1 && codes.length === 0 ? `${segments.join(' • ')} • No released set delta recorded.` : segments.join(' • ')
}

/** The linked snapshot job's id, when the evaluation names one. */
export function linkedJobId(evaluation: AdminSignalEvidence): number | null {
  const id = evaluation.snapshotJobId ?? evaluation.snapshotJob?.id ?? null
  return id !== null && Number.isInteger(id) && id > 0 ? id : null
}

function linkedJobTitle(evaluation: AdminSignalEvidence, id: number): string {
  const job = evaluation.snapshotJob?.id === id ? evaluation.snapshotJob : null
  const label = presentText(job?.operationLabel) ?? 'Snapshot refresh'
  const state = presentText(job?.stateLabel)
  const at = job === null ? null : activityAt(job)
  return `${label} job #${String(id)}${state === null ? '' : ` (${state})`}${at === null ? '' : ` as of ${formatInstant(at)}`}`
}

export function linkedJobCopy(evaluation: AdminSignalEvidence): string {
  const id = linkedJobId(evaluation)
  switch (evaluation.decision) {
    case 'queue':
      return id === null
        ? 'Queued plain snapshot work, but linked job evidence is unavailable.'
        : `Queued plain snapshot work as ${linkedJobTitle(evaluation, id)}.`
    case 'reuse':
      return id === null
        ? 'Reused existing snapshot work, but linked job evidence is unavailable.'
        : `Reused existing snapshot work with ${linkedJobTitle(evaluation, id)}.`
    case 'skip':
      return 'Skipped queueing new snapshot work.'
    case 'failed':
      return 'Failed closed and did not queue snapshot work.'
    default:
      return 'This row was treated as unavailable because the stored evidence was malformed.'
  }
}

// Actions.

export type JobAction = 'retry' | 'cancel'

export function actionConfirmCopy(action: JobAction, job: AdminCatalogJobSummary): string {
  return action === 'retry'
    ? `Retry ${job.operationLabel} job #${String(job.id)}?`
    : `Cancel ${job.operationLabel} job #${String(job.id)} before it runs?`
}

export function actionSuccessCopy(action: JobAction, job: AdminCatalogJobSummary): string {
  return action === 'retry'
    ? `Retried ${job.operationLabel} job #${String(job.id)}. It is queued again.`
    : `Cancelled ${job.operationLabel} job #${String(job.id)} before it started.`
}

/**
 * `409` `job-ineligible`: the action did not apply, and the job's current state. Without the
 * job's summary (`job` is `null`), only that its state changed; `id` names the job either way.
 */
export function actionIneligibleCopy(action: JobAction, job: AdminCatalogJobSummary | null, id: number | string): string {
  if (job === null) {
    return `${action === 'retry' ? 'Retry' : 'Cancel'} did not apply to job #${String(id)}; its state changed.`
  }
  const current = `${job.operationLabel} job #${String(job.id)} is currently ${job.stateLabel.toLowerCase()}.`
  return action === 'retry'
    ? `Retry is only available for retryable or discarded jobs. ${current}`
    : `Cancel is only available for queued or scheduled jobs. ${current}`
}

export function actionMissingCopy(action: JobAction, id: number | string): string {
  return `${action === 'retry' ? 'Retry' : 'Cancel'} could not be completed because refresh job #${String(id)} no longer exists.`
}

export function actionFailedCopy(action: JobAction): string {
  return `${action === 'retry' ? 'Retry' : 'Cancel'} could not be completed right now. Try again in a moment.`
}

export type CatalogEnqueue = 'snapshot-refresh' | 'snapshot-import' | 'seed-refresh'

export function enqueueSuccessCopy(kind: CatalogEnqueue, job: AdminCatalogJobSummary): string {
  const id = String(job.id)
  switch (kind) {
    case 'snapshot-refresh':
      return job.conflict ? `Snapshot refresh job #${id} is already queued or running.` : `Queued snapshot refresh job #${id}.`
    case 'snapshot-import':
      return job.conflict
        ? `Snapshot refresh job #${id} is already queued or running. Local snapshot file paths were not applied.`
        : `Queued local snapshot import job #${id}.`
    case 'seed-refresh':
      return job.conflict ? `Seed refresh job #${id} is already queued or running.` : `Queued seed refresh job #${id}.`
  }
}

export function enqueueFailureCopy(kind: CatalogEnqueue): string {
  switch (kind) {
    case 'snapshot-refresh':
      return 'Snapshot refresh could not be queued right now.'
    case 'snapshot-import':
      return 'Local snapshot import could not be queued right now.'
    case 'seed-refresh':
      return 'Seed refresh could not be queued right now.'
  }
}

export function pricingEnqueueSuccessCopy(job: AdminCatalogJobSummary): string {
  return job.conflict
    ? `Pricing refresh job #${String(job.id)} is already queued or running.`
    : `Queued pricing refresh job #${String(job.id)}.`
}

// Job detail.

export function jobModeLabel(job: AdminCatalogJobSummary): string {
  if (isPricingJob(job)) {
    return 'Pricing'
  }
  return job.sourceKind === 'seed' ? 'Seed' : job.sourceKind === 'snapshot' ? 'Snapshot' : 'Unknown'
}

export function countCopy(value: number | null): string {
  return value === null ? '—' : String(value)
}

/** The audit failure and, when it says something else, the job's own last error. */
export function failureDetails(job: AdminCatalogJobSummary): { title: string; detail: string }[] {
  const audit = presentText(isPricingJob(job) ? job.pricingRefreshErrorSummary : job.importErrorSummary)
  const execution = presentText(job.lastError)
  const details: { title: string; detail: string }[] = []
  if (audit !== null) {
    details.push({ title: isPricingJob(job) ? 'Pricing refresh audit failure' : 'Import audit failure', detail: audit })
  }
  if (execution !== null && execution !== audit) {
    details.push({ title: 'Job execution failure', detail: execution })
  }
  return details
}

/** A job route identifier the server could know: a positive whole number of at most 15 digits. */
export function isJobId(value: string): boolean {
  return /^[1-9]\d{0,14}$/u.test(value)
}
