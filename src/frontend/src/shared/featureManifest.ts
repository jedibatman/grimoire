import type { RouteRecordRaw } from 'vue-router'

/** Who sees a primary-navigation entry. The shell decides from session status; the server authorizes. */
export type FeatureNavVisibility = 'always' | 'signedIn' | 'analytics' | 'administrator'

/** The visibilities a navigation entry may carry, for the collector's checks. */
export const featureNavVisibilities: readonly FeatureNavVisibility[] = ['always', 'signedIn', 'analytics', 'administrator']

/**
 * One primary-navigation link. The shell renders entries by `order`, then by route name, around
 * its own API Docs link at order 70: lower orders before it, the rest after. Orders are spaced
 * by ten, with room between for a feature's second entry; each route has at most one entry.
 */
export interface FeatureNavEntry {
  readonly label: string
  readonly to: { readonly name: string }
  readonly visibility: FeatureNavVisibility
  readonly order: number
}

/**
 * What a feature's `index.ts` exports as `feature`: its routes, every component an `import()`
 * loader, and its navigation entries. `src/app/features.ts` collects every manifest by pattern.
 */
export interface FeatureManifest {
  readonly routes: readonly RouteRecordRaw[]
  readonly nav: readonly FeatureNavEntry[]
}
