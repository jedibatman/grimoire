import type { RouteRecordRaw } from 'vue-router'

import type { FeatureManifest } from '@/shared/featureManifest'

/**
 * The lazy playtest route, a sibling of the deck workspace. The app layer collects this module
 * statically, so it is part of the initial bundle: it holds only the route record with an
 * `import()` component, never a static value import or re-export, so every other playtest module
 * stays in the lazy `playtest` group. The URL holds only the deck identifier; the session handle
 * lives in the `grimoire:playtest` Session Storage entry. The server authorizes every call.
 */
export const playtestRoutes: RouteRecordRaw[] = [
  {
    path: '/decks/:id/playtest',
    name: 'playtest',
    component: () => import('./PlaytestView.vue'),
    meta: { title: 'Playtest', navSection: 'decks', requiresSession: true },
  },
]

/** This feature's route, with no navigation entry of its own (it sits under Decks), collected by `src/app/features.ts`. */
export const feature: FeatureManifest = {
  routes: playtestRoutes,
  nav: [],
}
