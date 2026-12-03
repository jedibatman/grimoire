import type { RouteRecordRaw } from 'vue-router'

import type { FeatureManifest } from '@/shared/featureManifest'

/**
 * The home route, open to everyone. Its view is the default route's lazy entry, which the bundle
 * budget counts with the initial JavaScript.
 */
export const homeRoutes: RouteRecordRaw[] = [
  {
    path: '/',
    name: 'home',
    component: () => import('./HomeView.vue'),
    meta: { title: 'Home' },
  },
]

/** This feature's routes and primary-navigation entry, collected by `src/app/features.ts`. */
export const feature: FeatureManifest = {
  routes: homeRoutes,
  nav: [{ label: 'Home', to: { name: 'home' }, visibility: 'always', order: 10 }],
}
