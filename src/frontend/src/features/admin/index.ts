import type { RouteRecordRaw } from 'vue-router'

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
    meta: { title: 'Refresh Job', requiresSession: true, requiresAdministrator: true },
  },
]
