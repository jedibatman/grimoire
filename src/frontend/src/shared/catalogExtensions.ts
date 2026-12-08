import type { Component, InjectionKey } from 'vue'
import type { LocationQuery } from 'vue-router'

/**
 * Extension seam between the catalog feature and features that embed controls in catalog pages.
 * The catalog feature never imports another feature: it injects these keys, renders whatever the
 * app layer provides, and renders nothing when a key is not provided.
 */

/** Normalized context values a catalog URL carries, by query parameter name. */
export type CatalogContextValues = Readonly<Record<string, string>>

/**
 * Extra URL state the catalog keeps on its canonical list URL and carries on its links. It must be
 * provided synchronously: the catalog list canonicalizes its address on mount.
 */
export interface CatalogUrlContext {
  /** The parameter names the canonical list URL and every catalog link keep. */
  readonly keys: readonly string[]
  /** The normalized values to keep from a query; unsupported values are dropped. */
  normalize(query: LocationQuery): CatalogContextValues
  /** True while the list must make no search request, given the catalog's own opened sets. */
  withholdResults(context: CatalogContextValues, openedSets: readonly string[]): boolean
}

/**
 * Parameters no catalog link ever carries, whatever a context lists: following a link must never
 * reopen the add-print dialog. Only the current detail URL holds them.
 */
export const catalogLinkExcludedKeys: readonly string[] = ['add_print', 'catalog_print_id']

/** Props the catalog list passes to the list-context slot. */
export interface CatalogListContextSlotProps {
  /** The catalog's parsed `sets[]` values. */
  openedSets: readonly string[]
  /** Applies one opened set to the catalog's set filter (`null` clears it) with a history replace. */
  selectOpenedSet: (code: string | null) => void
  /** The catalog answered that it is unavailable (absent, incompatible, or not ready). */
  catalogNotReady?: boolean
}

/** Props the catalog detail pages pass to the print-action slot. */
export interface CatalogPrintActionSlotProps {
  /** The print the page shows. */
  printId: string
  /** Every print shown on the current detail page, so a `catalog_print_id` can be checked. */
  pagePrintIds: readonly string[]
  /** The catalog's parsed `sets[]` values; Save and add another needs one. */
  openedSets?: readonly string[]
}

/** Props the catalog list passes to each result-extras component, for a result with a display print. */
export interface CatalogResultExtrasSlotProps {
  oracleCardId: string
  name: string
  displayPrintId: string
}

/** Props the catalog detail pages pass to each print-extras component, for one print. */
export interface CatalogPrintExtrasSlotProps {
  printId: string
  oracleCardId: string
  name: string
}

export const catalogUrlContextKey: InjectionKey<CatalogUrlContext> = Symbol('catalog-url-context')

/** Above the catalog list results: the add contexts, the opened-set selector, and the fallbacks. */
export const catalogListContextSlotKey: InjectionKey<Component<CatalogListContextSlotProps>> = Symbol(
  'catalog-list-context-slot',
)

/** A banner at the top of the catalog list, such as the re-identification notice. */
export const catalogListBannerSlotKey: InjectionKey<Component> = Symbol('catalog-list-banner-slot')

/** The print action on the Oracle and print detail pages. */
export const catalogPrintActionSlotKey: InjectionKey<Component<CatalogPrintActionSlotProps>> = Symbol(
  'catalog-print-action-slot',
)

/**
 * After each catalog list result's stats, for a result with a display print: every feature's
 * components, in order. An extension slot holds a list, filled from feature manifests by the app
 * layer; the list renders nothing when it is empty or not provided.
 */
export const catalogResultExtrasSlotKey: InjectionKey<readonly Component<CatalogResultExtrasSlotProps>[]> = Symbol(
  'catalog-result-extras-slot',
)

/** Beside each detail print row, outside its link, and once on the featured print. */
export const catalogPrintExtrasSlotKey: InjectionKey<readonly Component<CatalogPrintExtrasSlotProps>[]> = Symbol(
  'catalog-print-extras-slot',
)
