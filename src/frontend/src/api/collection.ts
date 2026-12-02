import { transport } from './client'
import type { components } from './generated/schema'
import { settle, type RequestOptions } from './outcome'
import { unreadableSuccessProblem, type ApiOutcome } from './problem'

type Schemas = components['schemas']

export type CollectionCardSummary = Schemas['CollectionCardSummary']
export type CollectionListResponse = Schemas['CollectionBrowserListResponse']
export type CollectionListMeta = Schemas['CollectionListMeta']
export type CollectionStats = Schemas['CollectionStatsRepresentation']
export type CollectionPricing = Schemas['CollectionPricingRepresentation']
export type CollectionItemResponse = Schemas['CollectionBrowserItemResponse']
export type CollectionPrint = Schemas['CollectionPrintRepresentation']
export type CollectionGame = Schemas['CollectionGame']
export type CollectionFinish = Schemas['CollectionFinish']
export type CollectionCondition = Schemas['CollectionCondition']
export type CollectionSortOrder = Schemas['CollectionSort']
export type CollectionImportPreview = Schemas['CollectionImportPreviewResponse']
export type CollectionImportRow = Schemas['CollectionImportRowResponse']
export type CollectionImportIssue = Schemas['CollectionImportIssueResponse']
export type CollectionImportTotals = Schemas['CollectionImportTotalsResponse']
export type CollectionImportApply = Schemas['CollectionImportApplyRequestBody']
export type CollectionImportApplyResult = Schemas['CollectionImportApplyResponse']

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
const isImportPreview = (body: unknown) =>
  isObject(body) &&
  typeof body['complete'] === 'boolean' &&
  typeof body['previewFingerprint'] === 'string' &&
  isObject(body['totals']) &&
  Array.isArray(body['rows']) &&
  Array.isArray(body['issues'])
const isImportApplied = (body: unknown) => isObject(body) && typeof body['copiesAdded'] === 'number'

/** Lists the signed-in owner's collection groups, by name or by highest value. */
export function listCollectionCards(
  sort: CollectionSortOrder = 'name_identity',
  options: RequestOptions = {},
): Promise<ApiOutcome<CollectionListResponse>> {
  // The server's default order is not sent.
  const query = sort === 'value_desc' ? { sort } : {}
  return shaped(
    settle(() => transport.GET('/app-api/collection/cards', { params: { query }, ...options }), options.signal),
    isList,
  )
}

/** Reads one owned group, addressed by any of its copies, with its catalog print when it has one. */
export function getCollectionCard(id: string, options: RequestOptions = {}): Promise<ApiOutcome<CollectionItemResponse>> {
  return shaped(
    settle(() => transport.GET('/app-api/collection/cards/{id}', { params: { path: { id } }, ...options }), options.signal),
    isItem,
  )
}

/** Adds copies and answers the resulting group. */
export function createCollectionCard(
  card: CollectionCardWrite,
  options: RequestOptions = {},
): Promise<ApiOutcome<CollectionCardSummary>> {
  // The create schema requires `quantity` and `finish`; the server answers its own field errors
  // when they are missing, so the browser sends what it has.
  const body = { card } as Schemas['CollectionCardCreateRequest']
  return shaped(settle(() => transport.POST('/app-api/collection/cards', { body, ...options }), options.signal), isSummary)
}

/** Updates the group the addressed copy belongs to and answers it under that copy's id. */
export function updateCollectionCard(
  id: string,
  card: CollectionCardWrite,
  options: RequestOptions = {},
): Promise<ApiOutcome<CollectionCardSummary>> {
  return shaped(
    settle(
      () => transport.PATCH('/app-api/collection/cards/{id}', { params: { path: { id } }, body: { card }, ...options }),
      options.signal,
    ),
    isSummary,
  )
}

/** Deletes every copy of the addressed group. */
export function deleteCollectionCard(id: string, options: RequestOptions = {}): Promise<ApiOutcome<void>> {
  return settle(
    () => transport.DELETE('/app-api/collection/cards/{id}', { params: { path: { id } }, ...options }),
    options.signal,
    { expectBody: false },
  )
}

/**
 * Previews one ManaBox CSV export without changing the collection. The server parses the file's
 * raw bytes and answers a preview, complete or not, which the browser holds until Save.
 */
export function previewCollectionImport(
  file: Blob,
  fileName: string,
  options: RequestOptions = {},
): Promise<ApiOutcome<CollectionImportPreview>> {
  return shaped(
    settle(
      () =>
        transport.POST('/app-api/collection/import/preview', {
          // The document types the binary part as a string; the serializer sends the file itself.
          body: { file: '' },
          bodySerializer: () => {
            const form = new FormData()
            form.append('file', file, fileName)
            return form
          },
          ...options,
        }),
      options.signal,
    ),
    isImportPreview,
  )
}

/**
 * Applies a held preview: the server rebuilds it from the source text and compares fingerprints.
 * A changed catalog or a forged fingerprint answers `collection-import-stale`; an incomplete
 * rebuild answers `collection-import-incomplete` with that preview.
 */
export function applyCollectionImport(
  request: CollectionImportApply,
  options: RequestOptions = {},
): Promise<ApiOutcome<CollectionImportApplyResult>> {
  return shaped(
    settle(() => transport.POST('/app-api/collection/import/apply', { body: request, ...options }), options.signal),
    isImportApplied,
  )
}
