import { existsSync, readdirSync, readFileSync } from 'node:fs'
import { dirname, resolve } from 'node:path'

import { describe, expect, it } from 'vitest'

import { collectFeatures, featureNav, featureProblems, featureRoutes, sortNav } from './features'

const sourceRoot = resolve(import.meta.dirname, '..')
const frontendRoot = resolve(sourceRoot, '..')
const featuresRoot = resolve(sourceRoot, 'features')
const found: Record<string, unknown> = import.meta.glob('../features/*/index.ts', { eager: true })

const loader = () => Promise.resolve({})

function manifest(routes: unknown[], nav: unknown[] = []) {
  return { feature: { routes, nav } }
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
    expect(featureNav.map((entry) => entry.order)).toEqual([...featureNav.map((entry) => entry.order)].sort((a, b) => a - b))
  })

  it('sorts features by directory name', () => {
    const collected = collectFeatures({
      '../features/zeta/index.ts': { feature: { routes: [], nav: [] } },
      '../features/alpha/index.ts': { feature: { routes: [], nav: [] } },
    })
    expect(collected.map((feature) => feature.name)).toEqual(['alpha', 'zeta'])
  })

  it('renders navigation ties by route name', () => {
    const entry = (name: string, order: number) => ({ label: name, to: { name }, visibility: 'always' as const, order })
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
          [{ label: 'Two', to: { name: 'two' }, visibility: 'signedIn', order: 10 }],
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
        [{ label: 'Nav', to: { name: 'nav' }, visibility: 'everyone', order: 10 }],
      ),
    })
    expect(problems).toHaveLength(3)
    expect(problems[0]).toBe('bare: index.ts exports no `feature` manifest with `routes` and `nav` arrays')
    expect(problems[1]).toBe('half: index.ts exports no `feature` manifest with `routes` and `nav` arrays')
    expect(problems[2]).toMatch(/^nav: a navigation entry is malformed/)
  })

  it('refuses two navigation entries for one route', () => {
    const entry = { label: 'One', to: { name: 'one' }, visibility: 'always', order: 10 }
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
