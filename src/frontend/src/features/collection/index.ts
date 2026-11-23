import type { RouteRecordRaw } from 'vue-router'

/**
 * Lazy collection routes. The app router imports this module statically, so it is part of the
 * initial bundle: it holds only route records with `import()` components and loader functions for
 * slot components. Lint rejects any static value import or re-export here, so no other collection
 * module can become initial.
 *
 * The `/cards` record is a placeholder that gives the `collection` bundle group its lazy entry.
 */
export const collectionRoutes: RouteRecordRaw[] = [
  {
    path: '/cards',
    name: 'collection',
    component: () => import('./CollectionPlaceholderView.vue'),
    meta: { title: 'Collection', requiresSession: true },
  },
]
