// Every deck call goes through this module, on the typed transport, with the shapes generated
// from the application OpenAPI document. Deck members are camelCase on the wire.
import { transport } from './client'
import type { components } from './generated/schema'
import { settle, type RequestOptions } from './outcome'
import { unreadableSuccessProblem, type ApiOutcome } from './problem'

type Schemas = components['schemas']

export type DeckSummary = Schemas['DeckSummaryResponse']
export type DeckList = Schemas['DeckListResponse']
export type Deck = Schemas['DeckResponse']
export type DeckWorkspace = Schemas['DeckWorkspaceResponse']
export type DeckEntry = Schemas['DeckEntryResponse']
export type DeckCommander = Schemas['DeckCommanderResponse']
export type DeckCard = Schemas['DeckCardResponse']
export type DeckPrint = Schemas['DeckPrintResponse']
export type DeckReport = Schemas['DeckReportResponse']
export type DeckEntryReport = Schemas['DeckEntryReportResponse']
export type DeckCatalogState = Schemas['DeckCatalogStateToken']
export type DeckEntrySection = Schemas['DeckEntrySectionToken']
export type DeckCommanderRole = Schemas['DeckCommanderRoleToken']
export type DeckImportMode = Schemas['DeckImportModeToken']
export type DeckImportPreview = Schemas['DeckImportPreviewResponse']
export type DeckImportPreviewRow = Schemas['DeckImportPreviewRowResponse']
export type DeckImportIssue = Schemas['DeckImportIssueResponse']
export type DeckImportMutationSummary = Schemas['DeckImportMutationSummaryResponse']
export type DeckImportApplyResult = Schemas['DeckImportApplyResponse']

/** A create: the name, and optionally a format, notes, and create-time import text. */
export interface DeckCreate {
  name: string
  format?: string | null
  notes?: string | null
  importText?: string | null
}

/** A metadata update; an omitted member is sent as `null` and left unchanged. Blank notes clear them. */
export interface DeckMetadata {
  name?: string | null
  format?: string | null
  notes?: string | null
}

export type DeckEntryPut = Schemas['DeckEntryPutRequestBody']

/** A commander designation; the role defaults to `commander` on the server. */
export interface DeckCommanderDesignation {
  oracleCardId: string
  catalogPrintId?: string | null
  role?: DeckCommanderRole | null
}

/** The client-held preview's inputs and fingerprints, resent on apply. */
export type DeckImportApply = Schemas['DeckImportApplyRequestBody']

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

const isList = (body: unknown) => isObject(body) && Array.isArray(body['decks'])
const isWorkspace = (body: unknown) =>
  isObject(body) &&
  isObject(body['deck']) &&
  typeof body['deck']['id'] === 'string' &&
  typeof body['deckFingerprint'] === 'string' &&
  Array.isArray(body['entries']) &&
  Array.isArray(body['commanders'])
const isPreview = (body: unknown) =>
  isObject(body) &&
  Array.isArray(body['rows']) &&
  Array.isArray(body['issues']) &&
  isObject(body['mutationSummary']) &&
  typeof body['complete'] === 'boolean'
const isApplied = (body: unknown) => isObject(body) && isWorkspace(body['workspace']) && isObject(body['mutationSummary'])

/** Lists the signed-in owner's decks, most recently updated first. */
export function listDecks(options: RequestOptions = {}): Promise<ApiOutcome<DeckList>> {
  return shaped(settle(() => transport.GET('/app-api/decks', { ...options }), options.signal), isList)
}

/**
 * Creates a deck and answers its workspace. Import text that previews incomplete answers the
 * `deck-import-incomplete` problem with the preview, and no deck is created.
 */
export function createDeck(deck: DeckCreate, options: RequestOptions = {}): Promise<ApiOutcome<DeckWorkspace>> {
  const body = {
    name: deck.name,
    format: deck.format ?? null,
    notes: deck.notes ?? null,
    importText: deck.importText ?? null,
  }
  return shaped(settle(() => transport.POST('/app-api/decks', { body, ...options }), options.signal), isWorkspace)
}

/** Reads one deck's workspace: the deck, its construction, and its report. */
export function getDeck(id: string, options: RequestOptions = {}): Promise<ApiOutcome<DeckWorkspace>> {
  return shaped(
    settle(() => transport.GET('/app-api/decks/{id}', { params: { path: { id } }, ...options }), options.signal),
    isWorkspace,
  )
}

/** Updates the deck's name, format, or notes and answers the refreshed workspace. */
export function updateDeck(id: string, metadata: DeckMetadata, options: RequestOptions = {}): Promise<ApiOutcome<DeckWorkspace>> {
  const body = { name: metadata.name ?? null, format: metadata.format ?? null, notes: metadata.notes ?? null }
  return shaped(
    settle(() => transport.PATCH('/app-api/decks/{id}', { params: { path: { id } }, body, ...options }), options.signal),
    isWorkspace,
  )
}

/** Deletes the deck with its entries and commanders. */
export function deleteDeck(id: string, options: RequestOptions = {}): Promise<ApiOutcome<void>> {
  return settle(() => transport.DELETE('/app-api/decks/{id}', { params: { path: { id } }, ...options }), options.signal, {
    expectBody: false,
  })
}

/** Adds an entry, or replaces the quantity of the entry with the same section, card, and print. */
export function putDeckEntry(id: string, entry: DeckEntryPut, options: RequestOptions = {}): Promise<ApiOutcome<DeckWorkspace>> {
  return shaped(
    settle(
      () => transport.PUT('/app-api/decks/{id}/entries', { params: { path: { id } }, body: entry, ...options }),
      options.signal,
    ),
    isWorkspace,
  )
}

/** Changes an entry's quantity; zero removes it. */
export function updateDeckEntry(
  id: string,
  entryId: string,
  quantity: number,
  options: RequestOptions = {},
): Promise<ApiOutcome<DeckWorkspace>> {
  return shaped(
    settle(
      () =>
        transport.PATCH('/app-api/decks/{id}/entries/{entryId}', {
          params: { path: { id, entryId } },
          body: { quantity },
          ...options,
        }),
      options.signal,
    ),
    isWorkspace,
  )
}

/** Removes an entry. */
export function removeDeckEntry(id: string, entryId: string, options: RequestOptions = {}): Promise<ApiOutcome<DeckWorkspace>> {
  return shaped(
    settle(
      () => transport.DELETE('/app-api/decks/{id}/entries/{entryId}', { params: { path: { id, entryId } }, ...options }),
      options.signal,
    ),
    isWorkspace,
  )
}

/** Designates a commander; the server removes that card's entries. */
export function designateDeckCommander(
  id: string,
  designation: DeckCommanderDesignation,
  options: RequestOptions = {},
): Promise<ApiOutcome<DeckWorkspace>> {
  const body = {
    oracleCardId: designation.oracleCardId,
    catalogPrintId: designation.catalogPrintId ?? null,
    role: designation.role ?? null,
  }
  return shaped(
    settle(() => transport.POST('/app-api/decks/{id}/commanders', { params: { path: { id } }, body, ...options }), options.signal),
    isWorkspace,
  )
}

/** Removes a commander designation; no entry is created. */
export function removeDeckCommander(
  id: string,
  commanderId: string,
  options: RequestOptions = {},
): Promise<ApiOutcome<DeckWorkspace>> {
  return shaped(
    settle(
      () =>
        transport.DELETE('/app-api/decks/{id}/commanders/{commanderId}', { params: { path: { id, commanderId } }, ...options }),
      options.signal,
    ),
    isWorkspace,
  )
}

/** Previews pasted deck-list text in `mode` without changing the deck. */
export function previewDeckImport(
  id: string,
  mode: DeckImportMode,
  text: string,
  options: RequestOptions = {},
): Promise<ApiOutcome<DeckImportPreview>> {
  return shaped(
    settle(
      () => transport.POST('/app-api/decks/{id}/import/preview', { params: { path: { id } }, body: { mode, text }, ...options }),
      options.signal,
    ),
    isPreview,
  )
}

/** Previews one uploaded deck-list file in `mode`; its raw bytes are parsed on the server. */
export function previewDeckImportFile(
  id: string,
  mode: DeckImportMode,
  file: Blob,
  fileName: string,
  options: RequestOptions = {},
): Promise<ApiOutcome<DeckImportPreview>> {
  return shaped(
    settle(
      () =>
        transport.POST('/app-api/decks/{id}/import/preview-file', {
          params: { path: { id } },
          // The document types the binary part as a string; the serializer sends the file itself.
          body: { mode, file: '' },
          bodySerializer: () => {
            const form = new FormData()
            form.append('mode', mode)
            form.append('file', file, fileName)
            return form
          },
          ...options,
        }),
      options.signal,
    ),
    isPreview,
  )
}

/**
 * Applies a client-held preview: the server rebuilds it from the text and mode and compares both
 * fingerprints. A changed deck or catalog answers `deck-import-stale`.
 */
export function applyDeckImport(
  id: string,
  request: DeckImportApply,
  options: RequestOptions = {},
): Promise<ApiOutcome<DeckImportApplyResult>> {
  return shaped(
    settle(
      () => transport.POST('/app-api/decks/{id}/import/apply', { params: { path: { id } }, body: request, ...options }),
      options.signal,
    ),
    isApplied,
  )
}
