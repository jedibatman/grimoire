import type { Component } from 'vue'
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
 * A shared extension slot: a list of components one feature's view renders in order, which any
 * feature may add to. `catalogResultExtras` and `catalogPrintExtras` are declared in
 * `catalogExtensions.ts`, and `collectionCardActions` in `collectionExtensions.ts`, with their
 * props.
 */
export type FeatureExtensionSlot = 'catalogResultExtras' | 'catalogPrintExtras' | 'collectionCardActions'

/** The shared extension slots, for the collector's checks and for the shell. */
export const featureExtensionSlots: readonly FeatureExtensionSlot[] = [
  'catalogResultExtras',
  'catalogPrintExtras',
  'collectionCardActions',
]

/** One component a feature adds to a shared extension slot. */
export interface FeatureExtension {
  /** Position within the slot; ties sort by feature directory. */
  readonly order: number
  readonly load: () => Promise<Component | { default: Component }>
}

/**
 * What a feature's `index.ts` exports as `feature`: its routes, every component an `import()`
 * loader, its navigation entries, and the components it adds to shared extension slots, each an
 * `import()` loader too. `src/app/features.ts` collects every manifest by pattern.
 */
export interface FeatureManifest {
  readonly routes: readonly RouteRecordRaw[]
  readonly nav: readonly FeatureNavEntry[]
  readonly extensions?: Readonly<Partial<Record<FeatureExtensionSlot, readonly FeatureExtension[]>>>
}
