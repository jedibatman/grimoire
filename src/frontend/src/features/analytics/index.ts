import type { RouteRecordRaw } from 'vue-router'

/**
 * The lazy analytics route. The app router imports this module statically, so it is part of the
 * initial bundle: it holds only the route record with an `import()` component, never a static
 * value import or re-export, so every other analytics module stays in the lazy `analytics` group.
 * The route needs a session and the analytics capability: the app router sends an anonymous
 * visitor to sign-in and a signed-in user without the capability to `/cards` with the denial
 * announced, before any dashboard request. The server still authorizes every call.
 */
export const analyticsRoutes: RouteRecordRaw[] = [
  {
    path: '/analytics',
    name: 'analytics',
    component: () => import('./AnalyticsDashboardView.vue'),
    meta: { title: 'Premium Analytics', requiresSession: true, requiresAnalytics: true },
  },
]
