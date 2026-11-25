import type { RouteRecordRaw } from 'vue-router'

/**
 * The lazy playtest route, a sibling of the deck workspace. The app router imports this module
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
    meta: { title: 'Playtest', requiresSession: true },
  },
]
