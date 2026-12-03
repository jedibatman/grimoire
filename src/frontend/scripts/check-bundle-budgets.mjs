// Checks the release JavaScript gzip budgets from Vite's build manifest.
//
//   initial  the static-import closure of the index.html entry, the lazy
//            src/features/home/ entry the default `/` route loads, and the
//            theme-boot.js head script                                     <= 256000 bytes
//   catalog  the static-import closure of the lazy src/features/catalog/
//            entries, minus anything already in the initial closure      <= 153600 bytes
//   accounts the static-import closure of the lazy src/features/accounts/
//            entries, minus anything already in the initial closure      <=  61440 bytes
//   admin    the static-import closure of the lazy src/features/admin/
//            entries, minus anything already in the initial closure      <=  61440 bytes
//   collection the static-import closure of the lazy src/features/collection/
//            entries, minus anything already in the initial closure      <=  61440 bytes
//   decks    the static-import closure of the lazy src/features/decks/
//            entries, minus anything already in the initial closure      <= 122880 bytes
//   analytics the static-import closure of the lazy src/features/analytics/
//            entries, minus anything already in the initial closure      <=  61440 bytes
//   playtest the static-import closure of the lazy src/features/playtest/
//            entries, minus anything already in the initial closure      <=  81920 bytes
//   glossary the static-import closure of the lazy src/features/glossary/
//            entries, minus anything already in the initial closure      <=  40960 bytes
//
// The session guard and session-status query are statically imported by the router, so they
// are part of the initial closure and count against the initial budget, not the accounts one.
// The same holds for the admin route records and the administrator guard; only the admin views
// and their copy are in the admin group (the session code imports the `@/api` barrel, so the
// adapters it re-exports, admin and analytics ones included, are initial). The collection route records and
// slot loaders in src/features/collection/index.ts are initial for the same reason; lint keeps
// that module free of static value imports, so everything else of the collection is lazy. The deck
// route records in src/features/decks/index.ts, the analytics ones in
// src/features/analytics/index.ts, the playtest ones in src/features/playtest/index.ts, and the
// glossary ones in src/features/glossary/index.ts, are initial in the same way.
// A chunk shared by two lazy groups (but not initial) counts against both.
//
// Every emitted JavaScript file must belong to one of these groups, so a new lazy import
// cannot escape both budgets unnoticed; add a group and budget when a new route needs one.
//
// Sizes are gzip at zlib's default level (what Vite's build report uses) of each emitted
// JavaScript file, summed. Images and CSS are excluded. Run after `vite build`.
import { readFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { gzipSync } from 'node:zlib'

const frontendRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..')
const dist = join(frontendRoot, 'dist')
const manifestPath = join(dist, '.vite', 'manifest.json')

const budgets = {
  initial: 256_000,
  catalog: 153_600,
  accounts: 61_440,
  admin: 61_440,
  collection: 61_440,
  decks: 122_880,
  analytics: 61_440,
  playtest: 81_920,
  glossary: 40_960,
}
const htmlEntry = 'index.html'
const defaultRouteSourcePrefix = 'src/features/home/'
/** The theme head script the Vite theme plugin emits; every page loads it before the entry. */
const themeBootKey = 'theme-boot.js'
/** Lazy route groups: each budget name and the source prefix of its lazy entries. */
const lazyGroups = [
  ['catalog', 'src/features/catalog/'],
  ['accounts', 'src/features/accounts/'],
  ['admin', 'src/features/admin/'],
  ['collection', 'src/features/collection/'],
  ['decks', 'src/features/decks/'],
  ['analytics', 'src/features/analytics/'],
  ['playtest', 'src/features/playtest/'],
  ['glossary', 'src/features/glossary/'],
]

function readManifest() {
  try {
    return JSON.parse(readFileSync(manifestPath, 'utf8'))
  } catch (error) {
    throw new Error(
      `Cannot read ${manifestPath}; run the frontend build with build.manifest enabled first. ` +
        `(${error instanceof Error ? error.message : String(error)})`,
      { cause: error },
    )
  }
}

/** Manifest keys reachable from `roots` through static `imports` only. */
function staticClosure(manifest, roots) {
  const seen = new Set()
  const pending = [...roots]
  while (pending.length > 0) {
    const key = pending.pop()
    if (seen.has(key)) {
      continue
    }
    const chunk = manifest[key]
    if (!chunk) {
      throw new Error(`Manifest entry ${key} is referenced but missing.`)
    }
    seen.add(key)
    pending.push(...(chunk.imports ?? []))
  }
  return seen
}

/** Lazy entries whose source sits under `prefix`; at least one must exist. */
function dynamicEntries(manifest, prefix) {
  const keys = Object.entries(manifest)
    .filter(([, chunk]) => chunk.isDynamicEntry && chunk.src?.startsWith(prefix))
    .map(([key]) => key)
  if (keys.length === 0) {
    throw new Error(`No lazy entry under ${prefix} was found in the manifest.`)
  }
  return keys
}

function javascriptFiles(manifest, keys) {
  return [...new Set([...keys].map((key) => manifest[key].file))]
    .filter((file) => file.endsWith('.js'))
    .sort()
}

function gzipBytes(file) {
  return gzipSync(readFileSync(join(dist, file))).length
}

function measure(name, files) {
  const sizes = files.map((file) => ({ file, bytes: gzipBytes(file) }))
  const total = sizes.reduce((sum, { bytes }) => sum + bytes, 0)
  const limit = budgets[name]
  const verdict = total <= limit ? 'ok' : 'OVER BUDGET'
  console.log(`${name}: ${total} / ${limit} bytes gzip (${verdict})`)
  for (const { file, bytes } of sizes) {
    console.log(`  ${bytes.toString().padStart(8)}  ${file}`)
  }
  return total <= limit
}

function main() {
  const manifest = readManifest()
  const entry = manifest[htmlEntry]
  if (!entry?.isEntry) {
    throw new Error(`The manifest has no ${htmlEntry} entry.`)
  }

  // The first paint of `/` needs the default route's lazy chunk, so it counts as initial.
  const defaultRouteEntries = dynamicEntries(manifest, defaultRouteSourcePrefix)
  if (!manifest[themeBootKey]?.file?.endsWith('.js')) {
    throw new Error(`The manifest has no ${themeBootKey} asset; the theme plugin did not run.`)
  }
  const initialKeys = staticClosure(manifest, [htmlEntry, themeBootKey, ...defaultRouteEntries])
  const initialFiles = javascriptFiles(manifest, initialKeys)
  if (initialFiles.length === 0) {
    throw new Error(`The ${htmlEntry} entry emitted no JavaScript.`)
  }

  const groupFiles = lazyGroups.map(([name, prefix]) => {
    const keys = [...staticClosure(manifest, dynamicEntries(manifest, prefix))].filter(
      (key) => !initialKeys.has(key),
    )
    return [name, javascriptFiles(manifest, keys)]
  })

  const verdicts = [
    measure('initial', initialFiles),
    ...groupFiles.map(([name, files]) => measure(name, files)),
  ]

  const attributed = new Set([...initialFiles, ...groupFiles.flatMap(([, files]) => files)])
  const unattributed = javascriptFiles(manifest, Object.keys(manifest)).filter(
    (file) => !attributed.has(file),
  )
  if (unattributed.length > 0) {
    console.error(`JavaScript outside every budget group: ${unattributed.join(', ')}`)
  }
  if (verdicts.includes(false) || unattributed.length > 0) {
    process.exitCode = 1
  }
}

try {
  main()
} catch (error) {
  console.error(error instanceof Error ? error.message : error)
  process.exitCode = 1
}
