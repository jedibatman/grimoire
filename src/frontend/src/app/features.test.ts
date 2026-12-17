import { existsSync, readdirSync, readFileSync } from 'node:fs'
import { dirname, resolve } from 'node:path'

import { describe, expect, it } from 'vitest'
import type { RouteRecordRaw } from 'vue-router'

import { featureExtensionSlots, featureNavPlacements, featureNavVisibilities } from '@/shared/featureManifest'

import {
  collectExtensions,
  collectFeatures,
  extensionLoaders,
  featureProblems,
  features,
  featureRoutes,
  type MenuItem,
  menuNav,
  navSection,
  placeNav,
  primaryNav,
  shellMenuLinks,
  sortNav,
} from './features'

const sourceRoot = resolve(import.meta.dirname, '..')
const frontendRoot = resolve(sourceRoot, '..')
const featuresRoot = resolve(sourceRoot, 'features')
const found: Record<string, unknown> = import.meta.glob('../features/*/index.ts', { eager: true })

const loader = () => Promise.resolve({})

function manifest(routes: unknown[], nav: unknown[] = []) {
  return { feature: { routes, nav } }
}

function extending(extensions: unknown) {
  return { feature: { routes: [], nav: [], extensions } }
}

describe('feature collection', () => {
  it('finds an index.ts with a sound manifest in every feature directory', () => {
    const directories = readdirSync(featuresRoot, { withFileTypes: true })
      .filter((entry) => entry.isDirectory())
      .map((entry) => entry.name)
      .sort()
    for (const directory of directories) {
      expect(existsSync(resolve(featuresRoot, directory, 'index.ts')), `${directory} has no index.ts`).toBe(true)
    }
    expect(Object.keys(found).sort()).toEqual(directories.map((directory) => `../features/${directory}/index.ts`))
    expect(featureProblems(found)).toEqual([])
  })

  it('keeps the collector glob to feature entrypoints', () => {
    const source = readFileSync(resolve(sourceRoot, 'app/features.ts'), 'utf8')
    expect(source).toContain(
      "import.meta.glob<{ feature: FeatureManifest }>('../features/*/index.ts', { eager: true })",
    )
    expect(source.match(/import\.meta\.glob/g)).toHaveLength(1)
  })

  it('hands the router every route and the shell every navigation entry', () => {
    expect(featureRoutes.map((route) => route.name)).toContain('home')
    expect(featureRoutes.every((route) => route.name !== 'not-found')).toBe(true)
  })

  it('places Collection, Decks, Catalog, and Analytics as the primary links, in that order', () => {
    expect(primaryNav.map((entry) => [entry.label, entry.to.name, entry.visibility, entry.order])).toEqual([
      ['Collection', 'collection', 'signedIn', 10],
      ['Decks', 'decks', 'signedIn', 20],
      ['Catalog', 'catalog', 'signedIn', 30],
      ['Analytics', 'analytics', 'analytics', 40],
    ])
    expect(primaryNav.every((entry) => entry.placement === 'primary')).toBe(true)
  })

  it('places Glossary, the rules support pages, API Docs, Admin, and Settings in the account menu, in that order', () => {
    const described = menuNav.map((item: MenuItem) =>
      item.kind === 'route'
        ? [item.kind, item.entry.label, item.entry.to.name, item.entry.visibility, item.entry.order]
        : [item.kind, item.link.label, item.link.href, item.link.visibility, item.link.order],
    )
    expect(described).toEqual([
      ['route', 'Glossary', 'glossary', 'signedIn', 10],
      ['route', 'Engine Coverage', 'rules-support', 'signedIn', 20],
      ['href', 'API Docs', '/api/docs', 'signedIn', 30],
      ['route', 'Admin', 'admin', 'administrator', 40],
      ['route', 'Settings', 'settings', 'signedIn', 50],
    ])
    expect(shellMenuLinks).toEqual([{ label: 'API Docs', href: '/api/docs', visibility: 'signedIn', order: 30 }])
    expect(menuNav.filter((item) => item.kind === 'href')).toHaveLength(1)
  })

  it('shows no entry to a signed-out visitor', () => {
    const visibilities = [
      ...primaryNav.map((entry) => entry.visibility),
      ...menuNav.map((item) => (item.kind === 'route' ? item.entry.visibility : item.link.visibility)),
    ] as string[]
    expect(visibilities).not.toContain('always')
    expect(featureNavVisibilities).toEqual(['signedIn', 'analytics', 'administrator'])
    expect(featureNavPlacements).toEqual(['primary', 'menu'])
  })

  it('puts a new feature\'s primary and menu entries in their own lists', () => {
    const placed = placeNav(
      collectFeatures({
        '../features/imports/index.ts': {
          feature: {
            routes: [],
            nav: [
              { label: 'Imports', to: { name: 'imports' }, visibility: 'signedIn', placement: 'primary', order: 15 },
              { label: 'Import History', to: { name: 'import-history' }, visibility: 'signedIn', placement: 'menu', order: 30 },
            ],
          },
        },
      }),
      [{ label: 'API Docs', href: '/api/docs', visibility: 'signedIn', order: 30 }],
    )
    expect(placed.primary.map((entry) => entry.label)).toEqual(['Imports'])
    // A shell link sorts by its label against an entry's route name: "API Docs" before "import-history".
    expect(placed.menu.map((item) => (item.kind === 'route' ? item.entry.label : item.link.label))).toEqual([
      'API Docs',
      'Import History',
    ])
  })

  it('sorts features by directory name', () => {
    const collected = collectFeatures({
      '../features/zeta/index.ts': { feature: { routes: [], nav: [] } },
      '../features/alpha/index.ts': { feature: { routes: [], nav: [] } },
    })
    expect(collected.map((feature) => feature.name)).toEqual(['alpha', 'zeta'])
  })

  it('renders navigation ties by route name', () => {
    const entry = (name: string, order: number) => ({
      label: name,
      to: { name },
      visibility: 'signedIn' as const,
      placement: 'primary' as const,
      order,
    })
    expect(sortNav([entry('zeta', 20), entry('beta', 20), entry('alpha', 30), entry('omega', 10)]).map((item) => item.to.name)).toEqual([
      'omega',
      'beta',
      'zeta',
      'alpha',
    ])
  })

  it('names both features that declare the same route name or path', () => {
    const problems = featureProblems({
      '../features/one/index.ts': manifest([{ path: '/shared', name: 'shared', component: loader }]),
      '../features/two/index.ts': manifest([
        { path: '/shared', name: 'other', component: loader },
        { path: '/two', name: 'shared', component: loader },
      ]),
    })
    expect(problems).toEqual([
      'route name shared is declared more than once, by one and two',
      'route path /shared is declared more than once, by one and two',
    ])
  })

  it('refuses a navigation entry that names no declared route', () => {
    expect(
      featureProblems({
        '../features/one/index.ts': manifest(
          [{ path: '/one', name: 'one', component: loader }],
          [{ label: 'Two', to: { name: 'two' }, visibility: 'signedIn', placement: 'menu', order: 10 }],
        ),
      }),
    ).toEqual(['one: navigation entry Two names no declared route (two)'])
  })

  it('refuses a missing or malformed manifest', () => {
    const problems = featureProblems({
      '../features/bare/index.ts': {},
      '../features/half/index.ts': { feature: { routes: [] } },
      '../features/nav/index.ts': manifest(
        [{ path: '/nav', name: 'nav', component: loader }],
        [{ label: 'Nav', to: { name: 'nav' }, visibility: 'everyone', placement: 'primary', order: 10 }],
      ),
      '../features/open/index.ts': manifest(
        [{ path: '/open', name: 'open', component: loader }],
        [{ label: 'Open', to: { name: 'open' }, visibility: 'always', placement: 'primary', order: 10 }],
      ),
    })
    expect(problems).toHaveLength(4)
    expect(problems[0]).toBe('bare: index.ts exports no `feature` manifest with `routes` and `nav` arrays')
    expect(problems[1]).toBe('half: index.ts exports no `feature` manifest with `routes` and `nav` arrays')
    expect(problems[2]).toMatch(/^nav: a navigation entry is malformed/)
    expect(problems[3]).toMatch(/^open: a navigation entry is malformed/)
  })

  it('refuses a navigation entry with a missing or unknown placement', () => {
    const problems = featureProblems({
      '../features/one/index.ts': manifest(
        [
          { path: '/one', name: 'one', component: loader },
          { path: '/two', name: 'two', component: loader },
        ],
        [
          { label: 'One', to: { name: 'one' }, visibility: 'signedIn', order: 10 },
          { label: 'Two', to: { name: 'two' }, visibility: 'signedIn', placement: 'footer', order: 20 },
        ],
      ),
    })
    expect(problems).toHaveLength(2)
    expect(problems[0]).toMatch(/^one: a navigation entry is malformed: .*"label":"One"/)
    expect(problems[1]).toMatch(/^one: a navigation entry is malformed: .*"placement":"footer"/)
  })

  it('reads the section a route names', () => {
    expect(navSection({ meta: { navSection: 'decks' } })).toBe('decks')
    expect(navSection({ meta: {} })).toBeNull()
    expect(navSection({ meta: { navSection: 7 } })).toBeNull()
  })

  it('names the sections of the child routes', () => {
    const sections: Record<string, string[]> = {}
    const visit = (routes: readonly RouteRecordRaw[]) => {
      for (const route of routes) {
        const section = navSection({ meta: { ...route.meta } })
        if (section !== null) {
          ;(sections[section] ??= []).push(String(route.name))
        }
        visit(route.children ?? [])
      }
    }
    visit(featureRoutes)
    for (const names of Object.values(sections)) {
      names.sort()
    }
    expect(sections).toEqual({
      collection: ['collection-card', 'collection-edit', 'collection-import-export', 'collection-new', 'collection-quick-add'],
      decks: ['deck', 'deck-edit', 'deck-new', 'playtest'],
      catalog: ['catalog-card', 'catalog-print'],
      'rules-support': ['rules-support-format'],
      glossary: ['glossary-mechanic'],
      admin: ['admin-job'],
      settings: ['email-change-confirm'],
    })
  })

  it('refuses a section that names no navigation entry', () => {
    expect(
      featureProblems({
        '../features/one/index.ts': manifest(
          [
            { path: '/one', name: 'one', component: loader },
            { path: '/one/:id', name: 'one-item', component: loader, meta: { navSection: 'one' } },
            { path: '/one/:id/edit', name: 'one-edit', component: loader, meta: { navSection: 'two' } },
            { path: '/two', name: 'two', component: loader },
          ],
          [{ label: 'One', to: { name: 'one' }, visibility: 'signedIn', placement: 'primary', order: 10 }],
        ),
      }),
    ).toEqual(['one: route one-edit names a section with no navigation entry (two)'])
  })

  it('refuses two navigation entries for one route', () => {
    const entry = { label: 'One', to: { name: 'one' }, visibility: 'signedIn', placement: 'primary', order: 10 }
    expect(
      featureProblems({
        '../features/one/index.ts': manifest([{ path: '/one', name: 'one', component: loader }], [entry]),
        '../features/two/index.ts': manifest([], [{ ...entry, label: 'Again' }]),
      }),
    ).toEqual(["two: navigation entry Again repeats another entry's route (one)"])
  })

  it('counts a trailing slash as the same route path, and lets an empty child share its parent path', () => {
    expect(
      featureProblems({
        '../features/one/index.ts': manifest([
          { path: '/one', name: 'one', component: loader, children: [{ path: '', name: 'one-index', component: loader }] },
        ]),
        '../features/two/index.ts': manifest([{ path: '/one/', name: 'two', component: loader }]),
      }),
    ).toEqual(['route path /one is declared more than once, by one and two'])
  })

  it('refuses a route component that is not an import() loader', () => {
    expect(
      featureProblems({
        '../features/one/index.ts': manifest([{ path: '/one', name: 'one', component: { name: 'OneView' } }]),
      }),
    ).toEqual(['one: route /one has a component that is not an import() loader'])
  })
})

describe('feature extensions', () => {
  it('names the three shared extension slots', () => {
    expect(featureExtensionSlots).toEqual(['catalogResultExtras', 'catalogPrintExtras', 'collectionCardActions'])
  })

  it('fills a slot from two features by order, then by feature directory, without editing the shell', () => {
    const first = () => Promise.resolve({})
    const second = () => Promise.resolve({})
    const third = () => Promise.resolve({})
    const collected = collectFeatures({
      '../features/zeta/index.ts': { feature: { routes: [], nav: [], extensions: { catalogResultExtras: [{ order: 20, load: third }] } } },
      '../features/alpha/index.ts': {
        feature: {
          routes: [],
          nav: [],
          extensions: {
            catalogResultExtras: [
              { order: 20, load: second },
              { order: 10, load: first },
            ],
          },
        },
      },
    })
    expect(collectExtensions(collected)).toEqual({
      catalogResultExtras: [first, second, third],
      catalogPrintExtras: [],
      collectionCardActions: [],
    })
  })

  it('holds an empty list for every slot no manifest fills', () => {
    expect(
      collectExtensions(collectFeatures({ '../features/one/index.ts': { feature: { routes: [], nav: [] } } })),
    ).toEqual({ catalogResultExtras: [], catalogPrintExtras: [], collectionCardActions: [] })

    expect(Object.keys(extensionLoaders)).toEqual([...featureExtensionSlots])
    for (const slot of featureExtensionSlots) {
      const filled = features.some(({ manifest }) => (manifest.extensions?.[slot]?.length ?? 0) > 0)
      if (!filled) {
        expect(extensionLoaders[slot], slot).toEqual([])
      }
    }
  })

  it('accepts sound extensions', () => {
    expect(
      featureProblems({
        '../features/one/index.ts': extending({
          catalogResultExtras: [{ order: 10, load: loader }],
          catalogPrintExtras: [],
        }),
      }),
    ).toEqual([])
  })

  it('refuses an extension for an unknown slot, naming the feature', () => {
    expect(
      featureProblems({
        '../features/one/index.ts': extending({ catalogFooter: [{ order: 10, load: loader }] }),
      }),
    ).toEqual(['one: an extension names an unknown slot (catalogFooter)'])
  })

  it('refuses an extension with no loader or no numeric order, and extensions that are not slot lists', () => {
    const problems = featureProblems({
      '../features/one/index.ts': extending({
        catalogPrintExtras: [{ order: 10 }, { order: '10', load: loader }, { order: Number.NaN, load: loader }, { order: 10, load: {} }],
      }),
      '../features/two/index.ts': extending([]),
      '../features/three/index.ts': extending({ collectionCardActions: { order: 10, load: loader } }),
    })
    expect(problems).toHaveLength(6)
    expect(problems[0]).toMatch(/^one: an extension for catalogPrintExtras is malformed: \{"order":10\}$/)
    expect(problems[1]).toMatch(/^one: an extension for catalogPrintExtras is malformed: .*"order":"10"/)
    expect(problems[2]).toMatch(/^one: an extension for catalogPrintExtras is malformed/)
    expect(problems[3]).toMatch(/^one: an extension for catalogPrintExtras is malformed/)
    expect(problems[4]).toBe('three: extensions for collectionCardActions are not a list')
    expect(problems[5]).toBe('two: `extensions` is not an object of slot lists')
  })
})

/** The entrypoint allowlist, read from the one place it lives. */
function entrypointAllowlist(): string[] {
  const source = readFileSync(resolve(frontendRoot, 'eslint.config.js'), 'utf8')
  const list = /const entrypointValueImports = \[([^\]]*)\]/.exec(source)?.[1]
  if (list === undefined) {
    throw new Error('eslint.config.js no longer declares entrypointValueImports.')
  }
  return [...list.matchAll(/'([^']+)'/g)].map((match) => match[1] ?? '')
}

function resolveModule(specifier: string, importer: string): string | undefined {
  let base: string
  if (specifier.startsWith('@/')) {
    base = resolve(sourceRoot, specifier.slice(2))
  } else if (specifier.startsWith('.')) {
    base = resolve(dirname(importer), specifier)
  } else {
    return undefined
  }
  return [base, `${base}.ts`, `${base}.vue`, resolve(base, 'index.ts')].find(
    (candidate) => /\.(ts|vue)$/.test(candidate) && existsSync(candidate),
  )
}

/**
 * Source files reachable from `src/main.ts` by static value imports and re-exports, without
 * passing through a feature entrypoint, whose own allowlisted imports would prove nothing. A
 * line-start regex, not a parser: it follows single-quoted specifiers only (the lint style), so
 * anything it misses can only fail this test, never pass it wrongly.
 */
function initialModules(): Set<string> {
  const entrypoint = /\/src\/features\/[^/]+\/index\.ts$/
  const seen = new Set<string>()
  const pending = [resolve(sourceRoot, 'main.ts')]
  while (pending.length > 0) {
    const file = pending.pop() ?? ''
    if (seen.has(file) || entrypoint.test(file)) {
      continue
    }
    seen.add(file)
    const source = readFileSync(file, 'utf8')
    const statements = source.matchAll(/^(?:import|export)\s+(?!type\b)(?:[^'";]*?\sfrom\s+)?'([^']+)'/gm)
    for (const [, specifier] of statements) {
      const target = specifier === undefined ? undefined : resolveModule(specifier, file)
      if (target !== undefined) {
        pending.push(target)
      }
    }
  }
  return seen
}

describe('entrypoint allowlist', () => {
  it('lists only modules the application already loads initially', () => {
    const allowlist = entrypointAllowlist()
    expect(allowlist.length).toBeGreaterThan(0)
    const initial = initialModules()
    for (const specifier of allowlist) {
      const file = resolveModule(specifier, resolve(sourceRoot, 'main.ts'))
      expect(file, `${specifier} does not resolve`).toBeDefined()
      expect(initial.has(file ?? ''), `${specifier} is not statically reachable from src/main.ts`).toBe(true)
    }
  })
})
