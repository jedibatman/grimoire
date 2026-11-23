import type { LocationQuery } from 'vue-router'

import type { CatalogContextValues, CatalogUrlContext } from '@/shared/catalogExtensions'

/**
 * Pure normalization of the collection URL parameters, shared by the catalog (through the app
 * layer, as its `CatalogUrlContext`) and the collection feature. Each parameter keeps only its
 * allowed values; anything else is dropped. Repeated parameters read their first value, as the
 * catalog's own parameters do.
 */

export type AcquisitionContext = 'single_card' | 'pack'
/** `/cards/new` also accepts the manual context. */
export type FormAcquisitionContext = AcquisitionContext | 'manual'
export type ReturnTo = 'show' | 'index'
export type AddPrint = 'true' | '1'
export type CollectionGame = 'pokemon' | 'lorcana' | 'yugioh' | 'other'
export type CollectionSort = 'value_desc'

/** Parameters the catalog list URL and every catalog link keep. */
export const collectionCatalogKeys = ['acquisition_context', 'return_to_card_id', 'return_to'] as const

/** Parameters only the current catalog detail URL keeps: they hold the add-print dialog open. */
export const collectionCatalogDetailKeys = ['add_print', 'catalog_print_id'] as const

/** The collection values a catalog URL can carry. */
export type CatalogCollectionValues = {
  acquisition_context?: AcquisitionContext
  return_to_card_id?: string
  return_to?: ReturnTo
  add_print?: AddPrint
  catalog_print_id?: string
}

/** The collection route parameters a `/cards` URL can carry. */
export type CollectionRouteValues = {
  sort?: CollectionSort
  acquisition_context?: FormAcquisitionContext
  game?: CollectionGame
  catalog_print_id?: string
  return_to?: ReturnTo
}

/** The collection route whose parameters are read: `/cards`, `/cards/new`, or `/cards/:id/edit`. */
export type CollectionRoute = 'list' | 'new' | 'edit'

const uuidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/iu

function first(value: LocationQuery[string] | undefined): string | null {
  if (value === undefined || value === null) {
    return null
  }
  const values = Array.isArray(value) ? value : [value]
  return values.find((item): item is string => typeof item === 'string') ?? null
}

function oneOf<T extends string>(allowed: readonly T[], raw: string | null): T | null {
  return allowed.find((value) => value === raw) ?? null
}

/** `single_card` or `pack`, and `manual` only where the caller allows it (`/cards/new`). */
export function normalizeAcquisitionContext(raw: string | null): AcquisitionContext | null
export function normalizeAcquisitionContext(raw: string | null, allowManual: true): FormAcquisitionContext | null
export function normalizeAcquisitionContext(raw: string | null, allowManual = false): FormAcquisitionContext | null {
  return oneOf<FormAcquisitionContext>(allowManual ? ['single_card', 'pack', 'manual'] : ['single_card', 'pack'], raw)
}

/** A hyphenated UUID in either case, written in lower case; anything else is dropped. */
export function normalizeUuid(raw: string | null): string | null {
  return raw !== null && uuidPattern.test(raw) ? raw.toLowerCase() : null
}

export function normalizeReturnTo(raw: string | null): ReturnTo | null {
  return oneOf<ReturnTo>(['show', 'index'], raw)
}

export function normalizeAddPrint(raw: string | null): AddPrint | null {
  return oneOf<AddPrint>(['true', '1'], raw)
}

/** The manual-entry games; MTG is never offered there, and Phoenix forwarded any string. */
export function normalizeGame(raw: string | null): CollectionGame | null {
  return oneOf<CollectionGame>(['pokemon', 'lorcana', 'yugioh', 'other'], raw)
}

export function normalizeSort(raw: string | null): CollectionSort | null {
  return oneOf<CollectionSort>(['value_desc'], raw)
}

/**
 * The collection values to keep from a catalog URL. With `pagePrintIds`, a `catalog_print_id` must
 * also name one of the prints on the current detail page.
 */
export function normalize(
  query: LocationQuery,
  options: { pagePrintIds?: readonly string[] } = {},
): CatalogCollectionValues {
  const values: CatalogCollectionValues = {}
  const acquisitionContext = normalizeAcquisitionContext(first(query['acquisition_context']))
  if (acquisitionContext) {
    values.acquisition_context = acquisitionContext
  }
  const returnToCardId = normalizeUuid(first(query['return_to_card_id']))
  if (returnToCardId) {
    values.return_to_card_id = returnToCardId
  }
  const returnTo = normalizeReturnTo(first(query['return_to']))
  if (returnTo) {
    values.return_to = returnTo
  }
  const addPrint = normalizeAddPrint(first(query['add_print']))
  if (addPrint) {
    values.add_print = addPrint
  }
  const printId = normalizeUuid(first(query['catalog_print_id']))
  const pagePrintIds = options.pagePrintIds?.map((id) => id.toLowerCase())
  if (printId && (pagePrintIds === undefined || pagePrintIds.includes(printId))) {
    values.catalog_print_id = printId
  }
  return values
}

/** The collection values to keep from a `/cards` route's URL. */
export function normalizeCollectionQuery(query: LocationQuery, route: CollectionRoute): CollectionRouteValues {
  const values: CollectionRouteValues = {}
  switch (route) {
    case 'list': {
      const sort = normalizeSort(first(query['sort']))
      if (sort) {
        values.sort = sort
      }
      break
    }
    case 'new': {
      const game = normalizeGame(first(query['game']))
      if (game) {
        values.game = game
      }
      const acquisitionContext = normalizeAcquisitionContext(first(query['acquisition_context']), true)
      if (acquisitionContext) {
        values.acquisition_context = acquisitionContext
      }
      break
    }
    case 'edit': {
      const printId = normalizeUuid(first(query['catalog_print_id']))
      if (printId) {
        values.catalog_print_id = printId
      }
      const returnTo = normalizeReturnTo(first(query['return_to']))
      if (returnTo) {
        values.return_to = returnTo
      }
      const acquisitionContext = normalizeAcquisitionContext(first(query['acquisition_context']))
      if (acquisitionContext) {
        values.acquisition_context = acquisitionContext
      }
      break
    }
  }
  return values
}

/**
 * True in the pack context while no opened set is chosen, as Phoenix's `pack_set_required?/1`:
 * the catalog list shows the prompt and makes no search request.
 */
export function withholdResults(context: CatalogContextValues, openedSets: readonly string[]): boolean {
  return context['acquisition_context'] === 'pack' && openedSets.length === 0
}

/** The catalog's URL context, which the app layer provides synchronously. */
export const collectionUrlContext: CatalogUrlContext = {
  keys: collectionCatalogKeys,
  normalize: (query) => normalize(query),
  withholdResults,
}
