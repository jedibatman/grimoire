import type { RouteRecordRaw } from 'vue-router'

import type { FeatureManifest } from '@/shared/featureManifest'

/**
 * Lazy catalog routes, rules support included. Every one needs a session; the views, adapter, and
 * query code load only when a catalog route is visited. `/catalog` keeps working as a short address
 * for the list and keeps any query it was given.
 */
export const catalogRoutes: RouteRecordRaw[] = [
  {
    path: '/catalog',
    redirect: (to) => ({ name: 'catalog', query: to.query, hash: to.hash }),
    meta: { requiresSession: true },
  },
  {
    path: '/catalog/mtg/cards',
    name: 'catalog',
    component: () => import('./CatalogListView.vue'),
    meta: { title: 'MTG Catalog', requiresSession: true },
  },
  {
    path: '/catalog/mtg/cards/:id',
    name: 'catalog-card',
    component: () => import('./CatalogDetailView.vue'),
    meta: { title: 'Card Detail', navSection: 'catalog', catalogDetail: 'oracle', requiresSession: true },
  },
  {
    path: '/catalog/mtg/prints/:id',
    name: 'catalog-print',
    component: () => import('./CatalogDetailView.vue'),
    meta: { title: 'Print Detail', navSection: 'catalog', catalogDetail: 'print', requiresSession: true },
  },
  {
    path: '/catalog/mtg/rules-support',
    name: 'rules-support',
    component: () => import('./rules-support/RulesSupportOverview.vue'),
    meta: { title: 'Engine Coverage', requiresSession: true },
  },
  {
    path: '/catalog/mtg/rules-support/:format',
    name: 'rules-support-format',
    component: () => import('./rules-support/RulesSupportFormatView.vue'),
    meta: { title: 'Engine Coverage', navSection: 'rules-support', requiresSession: true },
  },
]

/** This feature's routes and navigation entries, collected by `src/app/features.ts`. */
export const feature: FeatureManifest = {
  routes: catalogRoutes,
  nav: [
    { label: 'Catalog', to: { name: 'catalog' }, visibility: 'signedIn', placement: 'primary', order: 30 },
    { label: 'Engine Coverage', to: { name: 'rules-support' }, visibility: 'signedIn', placement: 'menu', order: 20 },
  ],
}
