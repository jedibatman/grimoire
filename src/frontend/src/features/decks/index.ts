import type { RouteRecordRaw } from 'vue-router'

import type { FeatureManifest } from '@/shared/featureManifest'

/**
 * Lazy deck routes. The app layer collects this module statically, so it is part of the initial
 * bundle: it holds only route records with `import()` components, never a static value import or
 * re-export, so every other deck module stays in the lazy `decks` group.
 */
export const deckRoutes: RouteRecordRaw[] = [
  {
    path: '/decks',
    name: 'decks',
    component: () => import('./DeckListView.vue'),
    meta: { title: 'Decks', requiresSession: true },
  },
  {
    path: '/decks/new',
    name: 'deck-new',
    component: () => import('./DeckFormView.vue'),
    meta: { title: 'New Deck', navSection: 'decks', requiresSession: true },
  },
  {
    path: '/decks/:id',
    name: 'deck',
    component: () => import('./DeckWorkspaceView.vue'),
    meta: { title: 'Deck', navSection: 'decks', requiresSession: true },
  },
  {
    path: '/decks/:id/edit',
    name: 'deck-edit',
    component: () => import('./DeckFormView.vue'),
    meta: { title: 'Edit Deck', navSection: 'decks', requiresSession: true },
  },
]

/** This feature's routes and navigation entries, collected by `src/app/features.ts`. */
export const feature: FeatureManifest = {
  routes: deckRoutes,
  nav: [{ label: 'Decks', to: { name: 'decks' }, visibility: 'signedIn', placement: 'primary', order: 20 }],
}
