import { transport } from './client'
import { isCollectionImportEnvelope, type CollectionImportPreviewEnvelope } from './collectionProblem'
import type { components, operations, paths } from './generated/schema'
import { settle, type RequestOptions } from './outcome'
import { unreadableSuccessProblem, type ApiOutcome } from './problem'

type Schemas = components['schemas']

export type CollectionCardSummary = Schemas['CollectionCardSummary']
export type CollectionListResponse = Schemas['CollectionBrowserListResponse']
export type CollectionListMeta = Schemas['CollectionListMeta']
export type CollectionStats = Schemas['CollectionStatsRepresentation']
export type CollectionPricing = Schemas['CollectionPricingRepresentation']
export type CollectionItemResponse = Schemas['CollectionBrowserItemResponse']
/**
 * The browser create's answer: the resulting group under `data`, the identifiers of the copies
 * this create inserted (the first is the group's own), and the owner's copies of the group's
 * print after the create, or `null` when the group has no print.
 */
export type CollectionCreateResult = Schemas['CollectionBrowserCreateResponse']
/**
 * The owner's copies of each requested Oracle card, one entry per distinct identifier in request
 * order, with a count for each print the owner holds.
 */
export type CollectionOwnedCounts = Schemas['CollectionOwnedCountsResponse']
export type CollectionOwnedCountEntry = Schemas['CollectionOwnedCountEntry']
export type CollectionOwnedPrintCount = Schemas['CollectionOwnedPrintCount']
/** What an undo did: copies removed now, copies kept because they changed since, and copies not found. */
export type CollectionUndoAddResult = Schemas['CollectionUndoAddResponse']
export type CollectionPrint = Schemas['CollectionPrintRepresentation']
export type CollectionGame = Schemas['CollectionGame']
export type CollectionFinish = Schemas['CollectionFinish']
export type CollectionCondition = Schemas['CollectionCondition']
export type CollectionSortOrder = Schemas['CollectionSort']
/** A registered import format, the `{format}` segment of the import routes. */
export type CollectionImportFormat = operations['PreviewCollectionImport']['parameters']['path']['format']
/** A registered export format, the `{format}` segment of the export routes. */
export type CollectionExportFormat = operations['ExportCollection']['parameters']['path']['format']
/**
 * How a Grimoire backup that names no account is imported: `use` its copy ids (the default) or
 * add every copy as `new`.
 */
export type CollectionNoAccountIds = NonNullable<
  operations['PreviewCollectionImport']['requestBody']['content']['multipart/form-data']['noAccountIds']
>
/** What an export of a format writes and leaves out, counted in copies. */
export type CollectionExportSummary = Schemas['CollectionExportSummaryResponse']
export type CollectionExportLeftOut = Schemas['CollectionExportLeftOutResponse']
/**
 * The preview envelope: the format, mode, completeness, fingerprint, source hash, and one section
 * per format, of which only the format's own is an object.
 */
export type CollectionImportPreview = CollectionImportPreviewEnvelope
/** The `manaBoxCsv` section of a preview: totals, rows, and issues. */
export type CollectionManaBoxCsvPreview = Schemas['CollectionManaBoxCsvPreviewResponse']
export type CollectionImportRow = Schemas['CollectionImportRowResponse']
export type CollectionImportIssue = Schemas['CollectionImportIssueResponse']
export type CollectionImportTotals = Schemas['CollectionImportTotalsResponse']
/** The `grimoireBackup` section of a preview: the document, totals, issues, and change groups. */
export type CollectionGrimoireBackupPreview = Schemas['CollectionBackupPreviewResponse']
export type CollectionBackupDocument = Schemas['CollectionBackupDocumentResponse']
export type CollectionBackupTotals = Schemas['CollectionBackupTotalsResponse']
export type CollectionBackupIssue = Schemas['CollectionBackupIssueResponse']
export type CollectionBackupChange = Schemas['CollectionBackupChangeResponse']
/** The `manaBoxCsv` section of an applied import: copies added, groups touched, and rows skipped. */
export type CollectionManaBoxCsvApplied = Schemas['CollectionManaBoxCsvAppliedResponse']
/** The `grimoireBackup` section of an applied import: the six counts. */
export type CollectionGrimoireBackupApplied = Schemas['CollectionBackupAppliedResponse']
type AppliedBase = Omit<Schemas['CollectionImportApplyResponse'], 'format' | 'manaBoxCsv' | 'grimoireBackup'>
/** The applied envelope: the format and one section per format, of which only the format's own is an object. */
export type CollectionImportApplied =
  | (AppliedBase & { format: 'manabox-csv'; manaBoxCsv: CollectionManaBoxCsvApplied; grimoireBackup: null })
  | (AppliedBase & { format: 'grimoire-backup'; manaBoxCsv: null; grimoireBackup: CollectionGrimoireBackupApplied })

/**
 * The `card` member of a browser write. Every member is optional: an update merges what it is
 * given, and the server, not the browser, decides what a create is missing and answers with its
 * own field errors.
 */
export type CollectionCardWrite = Schemas['CollectionCardUpdateRequest']['card']

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

/** A JSON success body of the expected shape, else an unreadable success. */
async function shaped<T>(pending: Promise<ApiOutcome<T>>, isShape: (body: unknown) => boolean): Promise<ApiOutcome<T>> {
  const outcome = await pending
  if (!outcome.ok || isShape(outcome.data)) {
    return outcome
  }
  return { ok: false, problem: unreadableSuccessProblem(200) }
}

const isSummary = (body: unknown) => isObject(body) && typeof body['id'] === 'string'
const isList = (body: unknown) => isObject(body) && Array.isArray(body['data']) && isObject(body['meta'])
const isItem = (body: unknown) => isObject(body) && isSummary(body['data']) && 'print' in body
const isCreated = (body: unknown) =>
  isObject(body) &&
  isSummary(body['data']) &&
  Array.isArray(body['added_copy_ids']) &&
  body['added_copy_ids'].every((copyId) => typeof copyId === 'string') &&
  (body['print_copy_count'] === null || typeof body['print_copy_count'] === 'number')
const isOwnedPrintCount = (body: unknown) =>
  isObject(body) && typeof body['catalog_print_id'] === 'string' && typeof body['copies'] === 'number'
const isOwnedCountEntry = (body: unknown) =>
  isObject(body) &&
  typeof body['oracle_card_id'] === 'string' &&
  typeof body['copies'] === 'number' &&
  Array.isArray(body['prints']) &&
  body['prints'].every(isOwnedPrintCount)
const isOwnedCounts = (body: unknown) =>
  isObject(body) && Array.isArray(body['data']) && body['data'].every(isOwnedCountEntry)
const isUndone = (body: unknown) =>
  isObject(body) &&
  typeof body['removed_copies'] === 'number' &&
  typeof body['changed_copies'] === 'number' &&
  typeof body['missing_copies'] === 'number'
const isManaBoxCsvApplied = (section: unknown) =>
  isObject(section) &&
  typeof section['copiesAdded'] === 'number' &&
  typeof section['groupsTouched'] === 'number' &&
  typeof section['rowsSkipped'] === 'number'
const isGrimoireBackupApplied = (section: unknown) =>
  isObject(section) &&
  ['copiesCreated', 'copiesUpdated', 'copiesDeleted', 'copiesUnchanged', 'copiesKeptNewer', 'copiesSkipped'].every(
    (member) => typeof section[member] === 'number',
  )
/** The applied envelope names a format whose section holds its counts, and has no other section. */
const isImportApplied = (body: unknown): body is CollectionImportApplied =>
  isObject(body) &&
  ((body['format'] === 'manabox-csv' && isManaBoxCsvApplied(body['manaBoxCsv']) && body['grimoireBackup'] === null) ||
    (body['format'] === 'grimoire-backup' && isGrimoireBackupApplied(body['grimoireBackup']) && body['manaBoxCsv'] === null))
const isLeftOut = (entry: unknown) => isObject(entry) && typeof entry['reason'] === 'string' && typeof entry['copies'] === 'number'
const isExportSummary = (body: unknown) =>
  isObject(body) &&
  typeof body['format'] === 'string' &&
  typeof body['copies'] === 'number' &&
  typeof body['copiesIncluded'] === 'number' &&
  Array.isArray(body['leftOut']) &&
  body['leftOut'].every(isLeftOut)

/** A JSON success body the guard narrows to `U`, else an unreadable success. */
async function narrowed<T, U extends T>(pending: Promise<ApiOutcome<T>>, isShape: (body: T) => body is U): Promise<ApiOutcome<U>> {
  const outcome = await pending
  if (!outcome.ok) {
    return outcome
  }
  return isShape(outcome.data) ? { ok: true, data: outcome.data } : { ok: false, problem: unreadableSuccessProblem(200) }
}

/**
 * The response header a browser change answer carries, with the value `true`, when an export of the
 * owner's collection was running when the change was saved: the change is not in that export.
 */
export const collectionExportRunningHeader = 'X-Grimoire-Collection-Export-Running'

const exportRunningListeners = new Set<() => void>()

/**
 * Calls `listener` once for each collection change whose answer says an export of the owner's
 * collection was running when it was saved. Returns the function that unsubscribes it.
 */
export function onCollectionExportRunning(listener: () => void): () => void {
  exportRunningListeners.add(listener)
  return () => {
    exportRunningListeners.delete(listener)
  }
}

/**
 * Wraps a change call: a `2xx` answer whose export-running header is exactly `true` calls every
 * listener once, before the outcome resolves. A listener that throws is ignored, as the client
 * ignores its own signal listeners, so the outcome stays what the answer says.
 */
function watchExportRunning<T extends { response: Response }>(call: () => Promise<T>): () => Promise<T> {
  return async () => {
    const result = await call()
    if (result.response.ok && result.response.headers.get(collectionExportRunningHeader) === 'true') {
      for (const listener of [...exportRunningListeners]) {
        try {
          listener()
        } catch {
          // A listener failure must not change the change's outcome.
        }
      }
    }
    return result
  }
}

/**
 * Lists the signed-in owner's collection groups, by name or by highest value, and only those whose
 * name, set code, or notes contain `q` when it is not blank. The stats describe the whole
 * collection either way.
 */
export function listCollectionCards(
  sort: CollectionSortOrder = 'name_identity',
  options: RequestOptions = {},
  q = '',
): Promise<ApiOutcome<CollectionListResponse>> {
  // Neither the server's default order nor a blank search is sent.
  const search = q.trim()
  const query = { ...(sort === 'value_desc' ? { sort } : {}), ...(search === '' ? {} : { q: search }) }
  return shaped(
    settle(() => transport.GET('/app-api/collection/cards', { params: { query }, ...options }), options.signal),
    isList,
  )
}

/**
 * Reads the owner's copies of up to 50 Oracle cards, sent as one comma-separated parameter. The
 * caller batches; the server refuses more than 50.
 */
export function getCollectionOwnedCounts(
  oracleCardIds: readonly string[],
  options: RequestOptions = {},
): Promise<ApiOutcome<CollectionOwnedCounts>> {
  const query = { oracle_card_ids: oracleCardIds.join(',') }
  return shaped(
    settle(() => transport.GET('/app-api/collection/owned-counts', { params: { query }, ...options }), options.signal),
    isOwnedCounts,
  )
}

/**
 * Undoes an add: deletes each listed copy of the owner that has not changed since it was inserted,
 * and keeps the rest.
 */
export function undoCollectionAdd(
  copyIds: readonly string[],
  options: RequestOptions = {},
): Promise<ApiOutcome<CollectionUndoAddResult>> {
  const body = { copy_ids: [...copyIds] }
  return shaped(
    settle(
      watchExportRunning(() => transport.POST('/app-api/collection/undo-add', { body, ...options })),
      options.signal,
    ),
    isUndone,
  )
}

/** Reads one owned group, addressed by any of its copies, with its catalog print when it has one. */
export function getCollectionCard(id: string, options: RequestOptions = {}): Promise<ApiOutcome<CollectionItemResponse>> {
  return shaped(
    settle(() => transport.GET('/app-api/collection/cards/{id}', { params: { path: { id } }, ...options }), options.signal),
    isItem,
  )
}

/** Adds copies and answers the resulting group with the copies it inserted and the print's copy count. */
export function createCollectionCard(
  card: CollectionCardWrite,
  options: RequestOptions = {},
): Promise<ApiOutcome<CollectionCreateResult>> {
  // The create schema requires `quantity` and `finish`; the server answers its own field errors
  // when they are missing, so the browser sends what it has.
  const body = { card } as Schemas['CollectionCardCreateRequest']
  return shaped(
    settle(
      watchExportRunning(() => transport.POST('/app-api/collection/cards', { body, ...options })),
      options.signal,
    ),
    isCreated,
  )
}

/** Updates the group the addressed copy belongs to and answers it under that copy's id. */
export function updateCollectionCard(
  id: string,
  card: CollectionCardWrite,
  options: RequestOptions = {},
): Promise<ApiOutcome<CollectionCardSummary>> {
  return shaped(
    settle(
      watchExportRunning(() =>
        transport.PATCH('/app-api/collection/cards/{id}', { params: { path: { id } }, body: { card }, ...options }),
      ),
      options.signal,
    ),
    isSummary,
  )
}

/** Deletes every copy of the addressed group. */
export function deleteCollectionCard(id: string, options: RequestOptions = {}): Promise<ApiOutcome<void>> {
  return settle(
    watchExportRunning(() => transport.DELETE('/app-api/collection/cards/{id}', { params: { path: { id } }, ...options })),
    options.signal,
    { expectBody: false },
  )
}

/** A multipart import body: the file, then each field in order. */
function importForm(file: Blob, fileName: string, fields: readonly (readonly [string, string])[]): FormData {
  const form = new FormData()
  form.append('file', file, fileName)
  for (const [name, value] of fields) {
    form.append(name, value)
  }
  return form
}

/** The `noAccountIds` part a request of `format` carries: one for a Grimoire backup, none otherwise. */
function noAccountIdsFields(
  format: CollectionImportFormat,
  noAccountIds: CollectionNoAccountIds,
): (readonly [string, string])[] {
  return format === 'grimoire-backup' ? [['noAccountIds', noAccountIds]] : []
}

/**
 * Previews one file of `format` in `mode` without changing the collection. The server reads the
 * file's raw bytes and answers a preview envelope, complete or not; the browser holds the chosen
 * file until Save sends it again. A Grimoire backup's preview also sends `noAccountIds`, which
 * decides how a backup that names no account is planned; no other format sends it.
 */
export function previewCollectionImport(
  format: CollectionImportFormat,
  file: Blob,
  fileName: string,
  mode: string,
  noAccountIds: CollectionNoAccountIds = 'use',
): Promise<ApiOutcome<CollectionImportPreview>> {
  const fields = [['mode', mode] as const, ...noAccountIdsFields(format, noAccountIds)]
  return narrowed(
    settle(
      () =>
        transport.POST('/app-api/collection/import/{format}/preview', {
          params: { path: { format } },
          // The document types the binary part as a string; the serializer sends the file itself.
          body: { file: '', mode },
          bodySerializer: () => importForm(file, fileName, fields),
        }),
      undefined,
    ),
    isCollectionImportEnvelope,
  )
}

/**
 * Applies a held preview: the browser sends the same file again with the preview's fingerprint,
 * and the server rebuilds the preview from it and compares. An out-of-date preview answers
 * `collection-import-stale`; an incomplete rebuild answers `collection-import-incomplete` with
 * that envelope.
 */
export function applyCollectionImport(
  format: CollectionImportFormat,
  file: Blob,
  fileName: string,
  mode: string,
  previewFingerprint: string,
  noAccountIds: CollectionNoAccountIds = 'use',
): Promise<ApiOutcome<CollectionImportApplied>> {
  const fields = [
    ['mode', mode] as const,
    ['previewFingerprint', previewFingerprint] as const,
    ...noAccountIdsFields(format, noAccountIds),
  ]
  return narrowed(
    settle(
      watchExportRunning(() =>
        transport.POST('/app-api/collection/import/{format}/apply', {
          params: { path: { format } },
          body: { file: '', mode, previewFingerprint },
          bodySerializer: () => importForm(file, fileName, fields),
        }),
      ),
      undefined,
    ),
    isImportApplied,
  )
}

/** The browser export route's path key in the generated schema. */
const exportPathKey = '/app-api/collection/export/{format}' satisfies keyof paths

/**
 * The address of the browser export of `format`: the schema's path key with the format filled in.
 * A page renders it as the `href` of a plain download link, so the browser's own request, with the
 * session cookie, saves the file the server names and the page never holds it.
 */
export function collectionExportPath(format: CollectionExportFormat): string {
  return exportPathKey.replace('{format}', encodeURIComponent(format))
}

/** Counts the copies an export of `format` writes and leaves out, with the reasons. */
export function getCollectionExportSummary(
  format: CollectionExportFormat,
  options: RequestOptions = {},
): Promise<ApiOutcome<CollectionExportSummary>> {
  return shaped(
    settle(
      () => transport.GET('/app-api/collection/export/{format}/summary', { params: { path: { format } }, ...options }),
      options.signal,
    ),
    isExportSummary,
  )
}
