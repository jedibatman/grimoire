import { nextTick } from 'vue'
import { createRouter, createWebHistory, type RouterHistory } from 'vue-router'

import NotFoundView from '@/app/NotFoundView.vue'
import { catalogRoutes } from '@/features/catalog'

export function createAppRouter(history: RouterHistory) {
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
      ...catalogRoutes,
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

export const appRouter = createAppRouter(createWebHistory('/'))
