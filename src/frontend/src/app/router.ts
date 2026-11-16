import type { QueryClient } from '@tanstack/vue-query'
import { nextTick } from 'vue'
import { createRouter, type RouteLocation, type RouterHistory } from 'vue-router'

import NotFoundView from '@/app/NotFoundView.vue'
import { accountRoutes } from '@/features/accounts'
import { catalogRoutes } from '@/features/catalog'
import { returnUrlQuery } from '@/shared/returnNavigation'
import { ensureSession, installSession } from '@/shared/session'

function isLinkTokenLocation(location: RouteLocation | undefined): boolean {
  return location?.matched.some((record) => record.meta['linkToken'] === true) ?? false
}

/**
 * Builds the app router. `main.ts` passes the browser history after it has stripped any link
 * token from the opening address; tests pass their own history and query client.
 */
export function createAppRouter(history: RouterHistory, queryClient: QueryClient) {
  const router = createRouter({
    history,
    routes: [
      {
        path: '/',
        name: 'workspace',
        component: () =>
          import('@/features/bootstrap').then(({ BootstrapLanding }) => BootstrapLanding),
        meta: { title: 'Workspace' },
      },
      ...catalogRoutes.map((record) => ({
        ...record,
        meta: { ...record.meta, requiresSession: true },
      })),
      ...accountRoutes,
      {
        path: '/:pathMatch(.*)*',
        name: 'not-found',
        component: NotFoundView,
        meta: { title: 'Page Not Found' },
      },
    ],
    scrollBehavior(to, from, savedPosition) {
      return savedPosition ?? (to.path === from.path ? false : { top: 0 })
    },
  })

  // A token route's beforeEnter redirects to its confirm route, and Vue Router records the
  // token location as the confirm route's `redirectedFrom`. Drop it before any later guard or
  // `currentRoute` can see it.
  router.beforeEach((to) => {
    if (isLinkTokenLocation(to.redirectedFrom)) {
      to.redirectedFrom = undefined
    }
  })

  installSession(router, queryClient)

  // Routes that need a signed-in user wait for session status. Anonymous: go to sign-in with a
  // safe return path. A problem (identity unavailable, network): stay, and let the shell show the
  // unavailable state with a retry instead of redirecting on a guess.
  router.beforeResolve(async (to) => {
    if (!to.matched.some((record) => record.meta['requiresSession'] === true)) {
      return true
    }
    const session = await ensureSession()
    if (session.ok && !session.data.authenticated) {
      return {
        name: 'log-in',
        query: { ...returnUrlQuery(router, to.fullPath), reason: 'sign-in-required' },
      }
    }
    return true
  })

  router.afterEach((to, from, failure) => {
    if (failure) {
      return
    }

    const title = typeof to.meta['title'] === 'string' ? to.meta['title'] : null
    document.title = title ? `${title} · Grimoire` : 'Grimoire'

    // Move focus to the new page's heading on path changes (not on first load or query-only
    // updates). Page headings carry tabindex="-1"; the main landmark is the fallback.
    if (from.matched.length > 0 && to.path !== from.path) {
      void nextTick(() => {
        const main = document.getElementById('main-content')
        const heading = main?.querySelector<HTMLElement>('h1[tabindex="-1"]')
        ;(heading ?? main)?.focus()
      })
    }
  })

  return router
}
