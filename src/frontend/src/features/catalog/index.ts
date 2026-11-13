import type { RouteRecordRaw } from 'vue-router'

/**
 * Lazy catalog routes. The app router composes these; the views, adapter, and query code load only
 * when a catalog route is visited.
 */
export const catalogRoutes: RouteRecordRaw[] = [
  {
    path: '/catalog',
    name: 'catalog',
    component: () => import('./CatalogListView.vue'),
    meta: { title: 'Catalog' },
  },
  {
    path: '/catalog/cards/:id',
    name: 'catalog-card',
    component: () => import('./CatalogCardView.vue'),
    meta: { title: 'Card Detail' },
  },
]
