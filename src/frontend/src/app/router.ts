import type { QueryClient } from '@tanstack/vue-query'
import { nextTick } from 'vue'
import { createRouter, type RouteLocation, type RouterHistory } from 'vue-router'

import NotFoundView from '@/app/NotFoundView.vue'
import { accountRoutes } from '@/features/accounts'
import { adminRoutes } from '@/features/admin'
import { analyticsRoutes } from '@/features/analytics'
import { catalogRoutes } from '@/features/catalog'
import { collectionRoutes } from '@/features/collection'
import { deckRoutes } from '@/features/decks'
import { glossaryRoutes } from '@/features/glossary'
import { playtestRoutes } from '@/features/playtest'
import { dropHeldLinkToken, signInRedirect } from '@/shared/returnNavigation'
import {
  administratorDeniedRedirect,
  analyticsDeniedRedirect,
  ensureSession,
  installSession,
  isRecentlyAuthenticated,
  requiresAdministrator,
  requiresAnalytics,
} from '@/shared/session'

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
        name: 'home',
        component: () => import('@/features/home').then(({ HomeView }) => HomeView),
        meta: { title: 'Home' },
      },
      ...catalogRoutes.map((record) => ({
        ...record,
        meta: { ...record.meta, requiresSession: true },
      })),
      ...accountRoutes,
      ...adminRoutes,
      ...collectionRoutes,
      ...deckRoutes,
      ...analyticsRoutes,
      ...playtestRoutes,
      ...glossaryRoutes,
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
  //
  // Routes that also need a recent sign-in (settings) go to reauthentication when the status says
  // the ten-minute window has passed; the server enforces the same window on every settings call.
  // `signInRedirect` sends a link confirm page back to settings with the reopen-link message and
  // drops its token unconsumed.
  //
  // Administrator routes send a signed-in non-administrator home with the denial announced, so no
  // console request is ever made for them. Analytics routes likewise send a signed-in user without
  // the analytics capability to the collection with the denial announced, before any dashboard
  // request. The status only routes; the server authorizes.
  router.beforeResolve(async (to) => {
    if (!to.matched.some((record) => record.meta['requiresSession'] === true)) {
      return true
    }
    const session = await ensureSession()
    if (!session.ok) {
      return true
    }
    if (!session.data.authenticated) {
      return signInRedirect(router, to, 'sign-in-required')
    }
    if (to.meta['requiresRecentAuthentication'] === true && !isRecentlyAuthenticated(session.data)) {
      return signInRedirect(router, to, 'reauthentication-required')
    }
    if (requiresAdministrator(to) && !session.data.isAdministrator) {
      return administratorDeniedRedirect()
    }
    if (requiresAnalytics(to) && !session.data.hasAnalyticsCapability) {
      return analyticsDeniedRedirect()
    }
    return true
  })

  router.afterEach((to, from, failure) => {
    if (failure) {
      return
    }

    // Leaving a link confirm page: a token its view never took (the page was replaced by the
    // unavailable state, or never rendered) must not wait in memory for a later visit.
    if (to.path !== from.path) {
      dropHeldLinkToken(from)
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
