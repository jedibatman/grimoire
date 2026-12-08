import type { RouteRecordRaw } from 'vue-router'

import { loadCatalogListBanner, loadCatalogListContext, loadCatalogPrintAction } from '@/features/collection'
import { featureExtensionSlots } from '@/shared/featureManifest'

import { extensionLoaders, featureRoutes } from './features'

/**
 * Test support: awaits the `import()` loaders of the named top-level routes. A test file calls it
 * with a top-level `await`, which runs while Vitest collects the file, outside every test and hook
 * budget, for every lazy view its tests render, whether a test awaits the navigation (`renderApp`,
 * `await router.push`) or not (a click, a form submission, or a redirect the page makes).
 * Otherwise the cold module load runs inside a test: inside the next Testing Library wait, which a
 * busy machine pushes past its 1000 millisecond default, or inside Vitest's 5 second test budget,
 * which a large view's first render passes near load 100. See "Frontend Tests Load Lazy Modules
 * Before Their Tests" in the `vue-frontend-application` spec.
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

/**
 * The loaders `AppShell.vue` passes to `defineAsyncComponent`: the three catalog slots' own, then
 * every extension slot's, slot by slot. `routeViews.test.ts` reads the shell's source to keep this
 * list in step with it.
 */
export const shellSlotLoaders: readonly (() => Promise<unknown>)[] = [
  loadCatalogListContext,
  loadCatalogListBanner,
  loadCatalogPrintAction,
  ...featureExtensionSlots.flatMap((slot) => extensionLoaders[slot]),
]

/**
 * Test support: awaits the shell's async slot components. A test file whose tests render a catalog
 * page inside `AppShell` calls it with a top-level `await`, as with `loadRouteViews`; otherwise the
 * shell loads them only once that page renders them, inside whatever wait follows.
 */
export async function loadShellSlots(loaders: readonly (() => Promise<unknown>)[] = shellSlotLoaders): Promise<void> {
  await Promise.all(loaders.map((load) => load()))
}
