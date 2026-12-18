import type { Component } from 'vue'
import type { RouteRecordRaw } from 'vue-router'

import type {
  CatalogListContextSlotProps,
  CatalogPrintActionSlotProps,
  CatalogPrintExtrasSlotProps,
  CatalogResultExtrasSlotProps,
} from '@/shared/catalogExtensions'
import type { FeatureManifest } from '@/shared/featureManifest'

/**
 * Lazy collection routes and slot loaders. The app layer collects this module statically, so it
 * is part of the initial bundle: it holds only route records with `import()` components and loader
 * functions for slot components. Lint rejects any static value import or re-export here, so no
 * other collection module can become initial.
 */
export const collectionRoutes: RouteRecordRaw[] = [
  {
    path: '/cards',
    name: 'collection',
    component: () => import('./CollectionListView.vue'),
    meta: { title: 'Collection', requiresSession: true },
  },
  {
    path: '/cards/new',
    name: 'collection-new',
    component: () => import('./CollectionFormView.vue'),
    meta: { title: 'New Card', navSection: 'collection', requiresSession: true },
  },
  {
    path: '/cards/import-export',
    name: 'collection-import-export',
    component: () => import('./CollectionImportExportView.vue'),
    meta: { title: 'Import And Export', navSection: 'collection', requiresSession: true },
  },
  // The page's old address; a bookmark or history entry lands on the page. An object redirect keeps
  // the old query and hash unless it sets its own, so it sets them empty to drop them.
  { path: '/cards/import', redirect: { name: 'collection-import-export', query: {}, hash: '' } },
  {
    path: '/cards/quick-add',
    name: 'collection-quick-add',
    component: () => import('./CollectionQuickAddView.vue'),
    meta: { title: 'Quick Add', navSection: 'collection', requiresSession: true },
  },
  {
    path: '/cards/:id',
    name: 'collection-card',
    component: () => import('./CollectionDetailView.vue'),
    meta: { title: 'Collection Card', navSection: 'collection', requiresSession: true },
  },
  {
    path: '/cards/:id/edit',
    name: 'collection-edit',
    component: () => import('./CollectionFormView.vue'),
    meta: { title: 'Edit Card', navSection: 'collection', requiresSession: true },
  },
]

/** The result-extras component: the owner's copies of a catalog result's card. */
function loadCatalogOwnedChip(): Promise<Component<CatalogResultExtrasSlotProps>> {
  return import('./CatalogOwnedChip.vue').then((module) => module.default as Component<CatalogResultExtrasSlotProps>)
}

/** The print-extras component: the owner's copies of a catalog print, with Add One. */
function loadCatalogPrintOwnership(): Promise<Component<CatalogPrintExtrasSlotProps>> {
  return import('./CatalogPrintOwnership.vue').then((module) => module.default as Component<CatalogPrintExtrasSlotProps>)
}

/**
 * This feature's routes, navigation entries, and the components it adds to the catalog's
 * extension slots, collected by `src/app/features.ts`.
 */
export const feature: FeatureManifest = {
  routes: collectionRoutes,
  nav: [{ label: 'Collection', to: { name: 'collection' }, visibility: 'signedIn', placement: 'primary', order: 10 }],
  extensions: {
    catalogResultExtras: [{ order: 10, load: loadCatalogOwnedChip }],
    catalogPrintExtras: [{ order: 10, load: loadCatalogPrintOwnership }],
  },
}

/** The list-context slot: add contexts, the opened-set selector, and the manual-entry fallback. */
export function loadCatalogListContext(): Promise<Component<CatalogListContextSlotProps>> {
  return import('./CatalogListContext.vue').then((module) => module.default as Component<CatalogListContextSlotProps>)
}

/** The list-banner slot: the re-identification notice. */
export function loadCatalogListBanner(): Promise<Component> {
  return import('./CatalogListBanner.vue').then((module) => module.default as Component)
}

/** The print-action slot: the add-print action and its dialog. */
export function loadCatalogPrintAction(): Promise<Component<CatalogPrintActionSlotProps>> {
  return import('./CatalogPrintAction.vue').then((module) => module.default as Component<CatalogPrintActionSlotProps>)
}
