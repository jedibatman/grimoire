import { transport } from './client'
import type { components, paths } from './generated/schema'
import { settle, type RequestOptions } from './outcome'
import { unreadableSuccessProblem, type ApiOutcome } from './problem'

export type { RequestOptions } from './outcome'

type Schemas = components['schemas']

export type CatalogSearchResponse = Schemas['CatalogSearchResponse']
export type CatalogSearchMeta = Schemas['CatalogSearchMeta']
export type CatalogOracleCardSummary = Schemas['CatalogOracleCardSummary']
export type CatalogOracleCardDetail = Schemas['CatalogOracleCardDetail']
export type CatalogPrint = Schemas['CatalogPrint']
export type CatalogIndividualPrint = Schemas['CatalogIndividualPrint']
export type CatalogGroupedPrints = Schemas['CatalogGroupedPrints']
export type CatalogPrintFamily = Schemas['CatalogPrintFamily']
export type CatalogFilterOptions = Schemas['CatalogFilterOptions']
export type CatalogSetFilterOption = Schemas['CatalogSetFilterOption']
export type CatalogCardFace = Schemas['CatalogCardFace']
export type CatalogSymbolToken = Schemas['CatalogSymbolToken']
export type CatalogOracleTextLine = Schemas['CatalogOracleTextLine']
export type CatalogOracleTextSegment = Schemas['CatalogOracleTextSegment']
export type CatalogLegalityRow = Schemas['CatalogLegalityRow']
export type CatalogPricesDisplay = Schemas['CatalogPricesDisplay']

/** Search and filter state sent to the catalog search. Blank values are never sent. */
export interface CatalogSearchRequest {
  /** Search text; blank or whitespace-only means browse and is not sent. */
  q?: string
  /** One-based page; 1 is the server default and is not sent. */
  page?: number
  sets?: readonly string[]
  rarities?: readonly string[]
  colors?: readonly string[]
  types?: readonly string[]
}

type SearchQuery = NonNullable<paths['/app-api/catalog/mtg/cards']['get']['parameters']['query']>

function nonBlank(values: readonly string[] | undefined): string[] {
  return (values ?? []).map((value) => value.trim()).filter((value) => value !== '')
}

/**
 * Searches or browses MTG Oracle cards. List filters go out as repeated bracket keys
 * (`sets[]=LEA&sets[]=M10`). Resolves with a success or problem outcome, including network
 * failures and unreadable success bodies; rejects only when the request is aborted.
 */
export async function searchCatalogCards(
  request: CatalogSearchRequest = {},
  options: RequestOptions = {},
): Promise<ApiOutcome<CatalogSearchResponse>> {
  const query: SearchQuery = {}
  const q = request.q?.trim()
  if (q) {
    query.q = q
  }
  if (request.page !== undefined && request.page !== 1) {
    query.page = request.page
  }
  const lists = [
    ['sets[]', request.sets],
    ['rarities[]', request.rarities],
    ['colors[]', request.colors],
    ['types[]', request.types],
  ] as const
  for (const [key, values] of lists) {
    const kept = nonBlank(values)
    if (kept.length > 0) {
      query[key] = kept
    }
  }

  return settle(
    () => transport.GET('/app-api/catalog/mtg/cards', { params: { query }, ...options }),
    options.signal,
  )
}

/** Unwraps a `{ data }` envelope; the outcome rules are the same as the search. */
async function unwrap<T>(pending: Promise<ApiOutcome<{ data: T }>>): Promise<ApiOutcome<T>> {
  const outcome = await pending
  if (!outcome.ok) {
    return outcome
  }
  // A JSON body without the `data` envelope is not a readable success.
  const body: unknown = outcome.data
  return typeof body === 'object' && body !== null && 'data' in body && outcome.data.data !== null
    ? { ok: true, data: outcome.data.data }
    : { ok: false, problem: unreadableSuccessProblem(200) }
}

/** Reads one Oracle card by its stable identifier. */
export function getCatalogCard(id: string, options: RequestOptions = {}): Promise<ApiOutcome<CatalogOracleCardDetail>> {
  return unwrap(
    settle(
      () => transport.GET('/app-api/catalog/mtg/cards/{id}', { params: { path: { id } }, ...options }),
      options.signal,
    ),
  )
}

/** Reads an Oracle card's print families and special prints. */
export function listCatalogCardPrints(
  id: string,
  options: RequestOptions = {},
): Promise<ApiOutcome<CatalogGroupedPrints>> {
  return unwrap(
    settle(
      () => transport.GET('/app-api/catalog/mtg/cards/{id}/prints', { params: { path: { id } }, ...options }),
      options.signal,
    ),
  )
}

/** Reads one print by its stable identifier. */
export function getCatalogPrint(id: string, options: RequestOptions = {}): Promise<ApiOutcome<CatalogIndividualPrint>> {
  return unwrap(
    settle(
      () => transport.GET('/app-api/catalog/mtg/prints/{id}', { params: { path: { id } }, ...options }),
      options.signal,
    ),
  )
}

/** Reads the set, rarity, and type options the filters offer. */
export function getCatalogFilterOptions(options: RequestOptions = {}): Promise<ApiOutcome<CatalogFilterOptions>> {
  return unwrap(
    settle(() => transport.GET('/app-api/catalog/mtg/filter-options', { ...options }), options.signal),
  )
}

/**
 * The print's own flavor name ("printed as") from its raw payload, or `null` when the payload has
 * none. The payload is untyped JSON, so anything but a non-blank string is ignored.
 */
export function printFlavorName(print: Pick<CatalogIndividualPrint, 'payload'>): string | null {
  const payload: unknown = print.payload
  if (typeof payload !== 'object' || payload === null || Array.isArray(payload)) {
    return null
  }
  const value = (payload as Record<string, unknown>)['flavor_name']
  return typeof value === 'string' && value.trim() !== '' ? value : null
}
