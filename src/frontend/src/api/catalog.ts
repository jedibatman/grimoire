import { transport } from './client'
import type { components } from './generated/schema'
import {
  classifyProblem,
  networkProblem,
  unreadableSuccessProblem,
  type ApiOutcome,
} from './problem'

type Schemas = components['schemas']

export type CatalogCardPage = Schemas['CatalogCardPage']
export type CatalogCardSummary = Schemas['CatalogCardSummary']
export type CatalogCardDetail = Schemas['CatalogCardDetail']
export type CatalogPrintSummary = Schemas['CatalogPrintSummary']
export type CatalogPrintDetail = Schemas['CatalogPrintDetail']

export interface CatalogCardsRequest {
  /** Search text; blank or whitespace-only means no search and is not sent. */
  q?: string
  /** One-based page; 1 is the server default and is not sent. */
  page?: number
}

export interface RequestOptions {
  signal?: AbortSignal
}

interface TransportResult<T> {
  data?: T
  error?: unknown
  response: Response
}

function isJson(response: Response): boolean {
  const mediaType = response.headers.get('Content-Type')?.split(';')[0]?.trim().toLowerCase() ?? ''
  return mediaType === 'application/json' || mediaType.endsWith('+json')
}

function isAbort(error: unknown, signal: AbortSignal | undefined): boolean {
  return signal?.aborted === true || (error instanceof Error && error.name === 'AbortError')
}

/**
 * Runs one transport call and folds every failure into a data outcome so callers can render it and
 * retry in place. Only cancellation still rejects, which lets the query layer discard the request.
 */
async function settle<T>(
  call: () => Promise<TransportResult<T>>,
  signal: AbortSignal | undefined,
): Promise<ApiOutcome<T>> {
  let result: TransportResult<T>
  try {
    result = await call()
  } catch (error) {
    if (isAbort(error, signal)) {
      throw error
    }
    // A success body that is not JSON (such as the HTML shell) fails to parse; anything else is transport.
    return { ok: false, problem: error instanceof SyntaxError ? unreadableSuccessProblem(null) : networkProblem }
  }

  const { data, error, response } = result
  if (response.ok) {
    return data !== undefined && isJson(response)
      ? { ok: true, data }
      : { ok: false, problem: unreadableSuccessProblem(response.status) }
  }
  return { ok: false, problem: classifyProblem(response.status, error) }
}

/**
 * Lists bootstrap catalog cards. Resolves with a success or problem outcome, including network
 * failures and unreadable success bodies; rejects only when the request is aborted.
 */
export async function listCatalogCards(
  request: CatalogCardsRequest = {},
  options: RequestOptions = {},
): Promise<ApiOutcome<CatalogCardPage>> {
  const query: { q?: string; page?: number } = {}
  const q = request.q?.trim()
  if (q) {
    query.q = q
  }
  if (request.page !== undefined && request.page !== 1) {
    query.page = request.page
  }

  return settle(
    () => transport.GET('/app-api/bootstrap/catalog/cards', { params: { query }, ...options }),
    options.signal,
  )
}

/** Reads one bootstrap catalog card by its stable identifier. Same outcome rules as the list. */
export async function getCatalogCard(
  id: string,
  options: RequestOptions = {},
): Promise<ApiOutcome<CatalogCardDetail>> {
  return settle(
    () => transport.GET('/app-api/bootstrap/catalog/cards/{id}', { params: { path: { id } }, ...options }),
    options.signal,
  )
}
