import { createRouter, createWebHistory } from 'vue-router'

import NotFoundView from '@/app/NotFoundView.vue'

export const appRouter = createRouter({
  history: createWebHistory('/'),
  routes: [
    {
      path: '/',
      name: 'workspace',
      component: () =>
        import('@/features/bootstrap').then(({ BootstrapLanding }) => BootstrapLanding),
    },
    {
      path: '/:pathMatch(.*)*',
      name: 'not-found',
      component: NotFoundView,
    },
  ],
})
