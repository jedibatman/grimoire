import { transport } from './client'
import type { components } from './generated/schema'
import { settle, type RequestOptions } from './outcome'
import type { ApiOutcome } from './problem'

export type { RequestOptions } from './outcome'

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
