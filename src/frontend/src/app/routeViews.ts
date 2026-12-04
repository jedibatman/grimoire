import type { RouteRecordRaw } from 'vue-router'

import { featureRoutes } from './features'

/**
 * Test support: awaits the `import()` loaders of the named top-level routes, so a test file can
 * load, in `beforeAll`, every view it reaches through a navigation it does not await (a click, a
 * form submission, or a redirect the page makes). Otherwise the cold module load runs inside the
 * next Testing Library wait and loses its 1000 millisecond default on a busy machine. Awaited
 * navigations (`renderApp`, `await router.push`) need no load. See "Navigation Test Waits Exclude
 * Cold View Loads" in the `vue-frontend-application` spec.
 */
export async function loadRouteViews(names: readonly string[], routes: readonly RouteRecordRaw[] = featureRoutes): Promise<void> {
  await Promise.all(
    names.map(async (name) => {
      const route = routes.find((record) => record.name === name)
      if (!route) {
        throw new Error(`Unknown route ${name}.`)
      }
      // `featureProblems` already rejects manifests whose route components are not functions.
      const component: unknown = route.component
      if (typeof component !== 'function') {
        throw new Error(`Route ${name} has no lazy component loader.`)
      }
      await (component as () => Promise<unknown>)()
    }),
  )
}
