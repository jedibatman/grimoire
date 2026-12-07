import type { RouteRecordRaw } from 'vue-router'

/**
 * Who sees a navigation entry. Every entry needs a signed-in user: a signed-out visitor sees no
 * navigation. The shell decides from session status; the server authorizes.
 */
export type FeatureNavVisibility = 'signedIn' | 'analytics' | 'administrator'

/** The visibilities a navigation entry may carry, for the collector's checks. */
export const featureNavVisibilities: readonly FeatureNavVisibility[] = ['signedIn', 'analytics', 'administrator']

/** Where the shell renders an entry: among the primary links, or in the account menu. */
export type FeatureNavPlacement = 'primary' | 'menu'

/** The placements a navigation entry may carry, for the collector's checks. */
export const featureNavPlacements: readonly FeatureNavPlacement[] = ['primary', 'menu']

/**
 * One navigation link. The shell renders each placement's entries by `order`, then by route name;
 * the account menu merges in the shell's own links (`shellMenuLinks` in `src/app/features.ts`) by
 * the same order. Orders are spaced by ten, with room between for later entries; each route has at
 * most one entry. A route names the entry it belongs under in `meta.navSection`, by that entry's
 * route name, so the entry is marked on its child pages.
 */
export interface FeatureNavEntry {
  readonly label: string
  readonly to: { readonly name: string }
  readonly visibility: FeatureNavVisibility
  readonly placement: FeatureNavPlacement
  /** Position within the placement. */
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
