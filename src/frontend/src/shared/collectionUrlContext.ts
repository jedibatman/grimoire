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
/** Quick Add's finish setting; Print Default is the absent value. */
export type QuickAddFinish = 'foil'
/** Quick Add's condition setting; Near Mint is the absent value. */
export type QuickAddCondition = 'mint' | 'light_played' | 'moderately_played' | 'heavily_played' | 'damaged'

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
  /** The list's search, trimmed; any length, since the view itself refuses one too long to send. */
  q?: string
  sort?: CollectionSort
  acquisition_context?: FormAcquisitionContext
  game?: CollectionGame
  catalog_print_id?: string
  return_to?: ReturnTo
  finish?: QuickAddFinish
  condition?: QuickAddCondition
  /** Quick Add's set setting, upper-cased; Any Set is the absent value. */
  set?: string
}

/**
 * The collection route whose parameters are read: `/cards`, `/cards/new`, `/cards/:id/edit`, or
 * `/cards/quick-add`.
 */
export type CollectionRoute = 'list' | 'new' | 'edit' | 'quick-add'

const uuidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/iu
const setCodePattern = /^[A-Z0-9]{1,32}$/u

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

/** The manual-entry games; MTG is never offered there, and any other string is dropped. */
export function normalizeGame(raw: string | null): CollectionGame | null {
  return oneOf<CollectionGame>(['pokemon', 'lorcana', 'yugioh', 'other'], raw)
}

export function normalizeSort(raw: string | null): CollectionSort | null {
  return oneOf<CollectionSort>(['value_desc'], raw)
}

/** The collection list's search, trimmed; a blank search is dropped. */
export function normalizeSearch(raw: string | null): string | null {
  const search = raw?.trim() ?? ''
  return search === '' ? null : search
}

/** `foil`; anything else, Print Default included, is dropped. */
export function normalizeFinish(raw: string | null): QuickAddFinish | null {
  return oneOf<QuickAddFinish>(['foil'], raw)
}

/** A condition other than Near Mint, the default, which is dropped like any other value. */
export function normalizeCondition(raw: string | null): QuickAddCondition | null {
  return oneOf<QuickAddCondition>(['mint', 'light_played', 'moderately_played', 'heavily_played', 'damaged'], raw)
}

/**
 * A set code, trimmed and upper-cased, of 1 to 32 letters or digits; anything else is dropped. The
 * Quick Add page also drops one the catalog's set options do not hold, once they load.
 */
export function normalizeSetCode(raw: string | null): string | null {
  const code = raw?.trim().toUpperCase() ?? ''
  return setCodePattern.test(code) ? code : null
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
      const search = normalizeSearch(first(query['q']))
      if (search) {
        values.q = search
      }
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
    case 'quick-add': {
      const finish = normalizeFinish(first(query['finish']))
      if (finish) {
        values.finish = finish
      }
      const condition = normalizeCondition(first(query['condition']))
      if (condition) {
        values.condition = condition
      }
      const set = normalizeSetCode(first(query['set']))
      if (set) {
        values.set = set
      }
      break
    }
  }
  return values
}

/**
 * True in the pack context while no opened set is chosen:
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
