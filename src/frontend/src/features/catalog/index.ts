import type { RouteRecordRaw } from 'vue-router'

/**
 * Lazy catalog routes, rules support included. The app router composes these and marks them as needing a session; the
 * views, adapter, and query code load only when a catalog route is visited. `/catalog` keeps
 * working as a short address for the list and keeps any query it was given.
 */
export const catalogRoutes: RouteRecordRaw[] = [
  {
    path: '/catalog',
    redirect: (to) => ({ name: 'catalog', query: to.query, hash: to.hash }),
  },
  {
    path: '/catalog/mtg/cards',
    name: 'catalog',
    component: () => import('./CatalogListView.vue'),
    meta: { title: 'MTG Catalog' },
  },
  {
    path: '/catalog/mtg/cards/:id',
    name: 'catalog-card',
    component: () => import('./CatalogDetailView.vue'),
    meta: { title: 'Card Detail', catalogDetail: 'oracle' },
  },
  {
    path: '/catalog/mtg/prints/:id',
    name: 'catalog-print',
    component: () => import('./CatalogDetailView.vue'),
    meta: { title: 'Print Detail', catalogDetail: 'print' },
  },
  {
    path: '/catalog/mtg/rules-support',
    name: 'rules-support',
    component: () => import('./rules-support/RulesSupportOverview.vue'),
    meta: { title: 'Rules Support' },
  },
  {
    path: '/catalog/mtg/rules-support/:format',
    name: 'rules-support-format',
    component: () => import('./rules-support/RulesSupportFormatView.vue'),
    meta: { title: 'Rules Support' },
  },
]
