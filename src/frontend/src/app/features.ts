import type { RouteRecordRaw } from 'vue-router'

import {
  type FeatureManifest,
  type FeatureNavEntry,
  featureNavPlacements,
  featureNavVisibilities,
  type FeatureNavVisibility,
} from '@/shared/featureManifest'

/**
 * Collects every feature's `feature` manifest from `src/features/<name>/index.ts` by pattern, so
 * adding a feature edits no file here, in `router.ts`, or in `AppShell.vue`. The entrypoints load
 * eagerly, as the router's static imports of them did; lint keeps each one to type imports,
 * `import()` loaders, and an allowlist of modules that are already initial. `features.test.ts`
 * pins this glob and checks the manifests with `featureProblems`.
 */
const modules = import.meta.glob<{ feature: FeatureManifest }>('../features/*/index.ts', { eager: true })

/** An account menu link the shell declares itself, to a page outside the router. */
export interface ShellMenuLink {
  readonly label: string
  readonly href: string
  readonly visibility: FeatureNavVisibility
  readonly order: number
}

/** One account menu item: a feature's `menu` entry, or one of the shell's own links. */
export type MenuItem =
  | { readonly kind: 'route'; readonly entry: FeatureNavEntry }
  | { readonly kind: 'href'; readonly link: ShellMenuLink }

/**
 * The shell's own account menu links, ordered among the features' `menu` entries. The server hosts
 * the documentation page, so that link leaves the app and no feature manifest can declare it.
 */
export const shellMenuLinks: readonly ShellMenuLink[] = [
  { label: 'API Docs', href: '/api/docs', visibility: 'signedIn', order: 30 },
]

export interface CollectedFeature {
  /** The feature's directory under `src/features/`. */
  readonly name: string
  readonly manifest: FeatureManifest
}

/** Code-unit order, so the result is the same on every machine and build. */
function compareText(left: string, right: string): number {
  return left < right ? -1 : left > right ? 1 : 0
}

/** The directory name in a glob key such as `../features/decks/index.ts`. */
export function featureDirectory(key: string): string {
  const match = /\/features\/([^/]+)\/index\.ts$/.exec(key)
  if (!match?.[1]) {
    throw new Error(`Unexpected feature entrypoint ${key}.`)
  }
  return match[1]
}

/** Glob results as features sorted by directory name. */
export function collectFeatures(found: Record<string, { feature: FeatureManifest }>): CollectedFeature[] {
  return Object.entries(found)
    .map(([key, module]) => ({ name: featureDirectory(key), manifest: module.feature }))
    .sort((left, right) => compareText(left.name, right.name))
}

/** Navigation entries by order, then by route name. */
export function sortNav(entries: readonly FeatureNavEntry[]): FeatureNavEntry[] {
  return [...entries].sort((left, right) => left.order - right.order || compareText(left.to.name, right.to.name))
}

function menuItemOrder(item: MenuItem): number {
  return item.kind === 'route' ? item.entry.order : item.link.order
}

/** What breaks a tie of order in the account menu: an entry's route name, a shell link's label. */
function menuItemTieBreak(item: MenuItem): string {
  return item.kind === 'route' ? item.entry.to.name : item.link.label
}

/**
 * The features' navigation entries by placement: the primary links by order then route name, and
 * the account menu's entries merged with the shell's links, by order, then route name or label.
 */
export function placeNav(
  collected: readonly CollectedFeature[],
  shellLinks: readonly ShellMenuLink[],
): { primary: FeatureNavEntry[]; menu: MenuItem[] } {
  const entries = collected.flatMap(({ manifest }) => manifest.nav)
  const menu: MenuItem[] = [
    ...entries.filter((entry) => entry.placement === 'menu').map((entry) => ({ kind: 'route' as const, entry })),
    ...shellLinks.map((link) => ({ kind: 'href' as const, link })),
  ]
  return {
    primary: sortNav(entries.filter((entry) => entry.placement === 'primary')),
    menu: menu.sort(
      (left, right) =>
        menuItemOrder(left) - menuItemOrder(right) || compareText(menuItemTieBreak(left), menuItemTieBreak(right)),
    ),
  }
}

export const features: readonly CollectedFeature[] = collectFeatures(modules)
export const featureRoutes: RouteRecordRaw[] = features.flatMap(({ manifest }) => [...manifest.routes])

const placed = placeNav(features, shellMenuLinks)
/** Entries placed `primary`, by order then route name. */
export const primaryNav: readonly FeatureNavEntry[] = placed.primary
/** Entries placed `menu` and the shell's links, by order, then route name or label. */
export const menuNav: readonly MenuItem[] = placed.menu

/** The section a route names, or `null`. */
export function navSection(route: { meta: Record<string, unknown> }): string | null {
  const section = route.meta['navSection']
  return typeof section === 'string' ? section : null
}

/** `aria-current="true"` for the entry named `name` on a route that names it as its section. */
export function sectionMark(route: { meta: Record<string, unknown> }, name: string): { 'aria-current'?: 'true' } {
  return navSection(route) === name ? { 'aria-current': 'true' } : {}
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null
}

/** A path without a trailing slash, so `/x` and `/x/` count as the same path. */
function normalizePath(path: string): string {
  return path.length > 1 ? path.replace(/\/+$/, '') : path
}

/**
 * Each route record with its full, normalized path, children included. An empty child path
 * renders at its parent's path, so it is marked `inherited` and claims no path of its own.
 */
function* walkRoutes(
  routes: readonly unknown[],
  parentPath = '',
): Generator<{ record: unknown; path: unknown; inherited: boolean }> {
  for (const record of routes) {
    const own = isRecord(record) ? record['path'] : undefined
    const path =
      typeof own !== 'string'
        ? undefined
        : own.startsWith('/') || parentPath === ''
          ? normalizePath(own)
          : own === ''
            ? parentPath
            : normalizePath(`${parentPath.replace(/\/$/, '')}/${own}`)
    yield { record, path, inherited: own === '' && parentPath !== '' }
    if (isRecord(record) && Array.isArray(record['children']) && typeof path === 'string') {
      yield* walkRoutes(record['children'], path)
    }
  }
}

function claim(claims: Map<string, string[]>, key: string, feature: string): void {
  claims.set(key, [...(claims.get(key) ?? []), feature])
}

/**
 * Every problem with a set of glob results: a missing or malformed manifest, a route component
 * that is not an `import()` loader, a route name or path two features declare, a navigation
 * entry that is malformed (a missing or unknown visibility or placement included), names no
 * declared route, or repeats another entry's route, or a route whose section names no navigation
 * entry. Empty when the set is sound.
 */
export function featureProblems(found: Record<string, unknown>): string[] {
  const problems: string[] = []
  const names = new Map<string, string[]>()
  const paths = new Map<string, string[]>()
  const navEntries: { feature: string; entry: unknown }[] = []
  const sections: { feature: string; route: string; section: unknown }[] = []

  for (const key of Object.keys(found).sort(compareText)) {
    const feature = featureDirectory(key)
    const module = found[key]
    const manifest = isRecord(module) ? module['feature'] : undefined
    if (!isRecord(manifest) || !Array.isArray(manifest['routes']) || !Array.isArray(manifest['nav'])) {
      problems.push(`${feature}: index.ts exports no \`feature\` manifest with \`routes\` and \`nav\` arrays`)
      continue
    }
    for (const { record, path, inherited } of walkRoutes(manifest['routes'])) {
      if (!isRecord(record) || typeof path !== 'string') {
        problems.push(`${feature}: a route record has no path`)
        continue
      }
      if ('component' in record && typeof record['component'] !== 'function') {
        problems.push(`${feature}: route ${path} has a component that is not an import() loader`)
      }
      if (typeof record['name'] === 'string') {
        claim(names, record['name'], feature)
      }
      if (!inherited) {
        claim(paths, path, feature)
      }
      const meta = record['meta']
      if (isRecord(meta) && meta['navSection'] !== undefined) {
        sections.push({
          feature,
          route: typeof record['name'] === 'string' ? record['name'] : path,
          section: meta['navSection'],
        })
      }
    }
    for (const entry of manifest['nav']) {
      navEntries.push({ feature, entry })
    }
  }

  for (const [label, claims] of [
    ['route name', names],
    ['route path', paths],
  ] as const) {
    for (const [value, owners] of claims) {
      if (owners.length > 1) {
        problems.push(`${label} ${value} is declared more than once, by ${owners.join(' and ')}`)
      }
    }
  }

  const navRoutes = new Set<string>()
  for (const { feature, entry } of navEntries) {
    const to = isRecord(entry) ? entry['to'] : undefined
    const routeName = isRecord(to) ? to['name'] : undefined
    if (
      !isRecord(entry) ||
      typeof entry['label'] !== 'string' ||
      entry['label'] === '' ||
      typeof routeName !== 'string' ||
      !(featureNavVisibilities as readonly unknown[]).includes(entry['visibility']) ||
      !(featureNavPlacements as readonly unknown[]).includes(entry['placement']) ||
      typeof entry['order'] !== 'number' ||
      !Number.isFinite(entry['order'])
    ) {
      problems.push(`${feature}: a navigation entry is malformed: ${JSON.stringify(entry)}`)
    } else if (!names.has(routeName)) {
      problems.push(`${feature}: navigation entry ${entry['label']} names no declared route (${routeName})`)
    } else if (navRoutes.has(routeName)) {
      problems.push(`${feature}: navigation entry ${entry['label']} repeats another entry's route (${routeName})`)
    }
    if (typeof routeName === 'string') {
      navRoutes.add(routeName)
    }
  }

  for (const { feature, route, section } of sections) {
    if (typeof section !== 'string' || !navRoutes.has(section)) {
      problems.push(`${feature}: route ${route} names a section with no navigation entry (${String(section)})`)
    }
  }
  return problems
}
