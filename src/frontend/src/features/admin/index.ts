import type { RouteRecordRaw } from 'vue-router'

import type { FeatureManifest } from '@/shared/featureManifest'

/**
 * Lazy administrator routes. Both need a session and an administrator: the app router sends an
 * anonymous visitor to sign-in and a signed-in non-administrator to `/` with the denial message,
 * before any console request. The server still authorizes every call.
 */
export const adminRoutes: RouteRecordRaw[] = [
  {
    path: '/admin',
    name: 'admin',
    component: () => import('./AdminConsoleView.vue'),
    meta: { title: 'Operator Console', requiresSession: true, requiresAdministrator: true },
  },
  {
    path: '/admin/jobs/:id',
    name: 'admin-job',
    component: () => import('./AdminJobView.vue'),
    meta: { title: 'Refresh Job', navSection: 'admin', requiresSession: true, requiresAdministrator: true },
  },
]

/** This feature's routes and navigation entries, collected by `src/app/features.ts`. */
export const feature: FeatureManifest = {
  routes: adminRoutes,
  nav: [{ label: 'Admin', to: { name: 'admin' }, visibility: 'administrator', placement: 'menu', order: 40 }],
}
