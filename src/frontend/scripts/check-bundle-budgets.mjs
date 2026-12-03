// Checks the release JavaScript gzip budgets from Vite's build manifest.
//
//   initial  the static-import closure of the index.html entry, the lazy
//            src/features/home/ entry the default `/` route loads, and the
//            theme-boot.js head script                                     <= 256000 bytes
//   <group>  for each src/features/<name>/budget.json, the static-import
//            closure of the lazy src/features/<name>/ entries, minus
//            anything already in the initial closure                     <= its gzipBytes
//
// A budget.json reads `{ "group": "<name>", "gzipBytes": <limit> }`. A feature with its own lazy
// route group declares one beside its index.ts; the default route's feature (home) has none,
// because its lazy entry counts as initial.
//
// The app layer collects every feature entrypoint (src/features/*/index.ts) statically, and the
// router statically imports the session guard and session-status query, so all of those are part
// of the initial closure and count against the initial budget. Lint keeps each entrypoint to type
// imports, import() loaders, and an allowlist of modules that are already initial, so everything
// else of a feature is lazy. A chunk shared by two lazy groups (but not initial) counts against
// both.
//
// Every emitted JavaScript file must belong to one of these groups, so a new lazy import
// cannot escape every budget unnoticed; a new lazy feature adds its own budget.json.
//
// Sizes are gzip at zlib's default level (what Vite's build report uses) of each emitted
// JavaScript file, summed. Images and CSS are excluded. Run after `vite build`.
import { existsSync, readdirSync, readFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { gzipSync } from 'node:zlib'

const frontendRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..')
const dist = join(frontendRoot, 'dist')
const manifestPath = join(dist, '.vite', 'manifest.json')

const featuresRoot = join(frontendRoot, 'src', 'features')
const initialBudget = 256_000
const htmlEntry = 'index.html'
const defaultRouteFeature = 'home'
const defaultRouteSourcePrefix = `src/features/${defaultRouteFeature}/`
/** The theme head script the Vite theme plugin emits; every page loads it before the entry. */
const themeBootKey = 'theme-boot.js'

/** Lazy route groups from each feature's budget.json, sorted by feature directory. */
function readLazyGroups() {
  const groups = readdirSync(featuresRoot, { withFileTypes: true })
    .filter((entry) => entry.isDirectory() && existsSync(join(featuresRoot, entry.name, 'budget.json')))
    .map((entry) => entry.name)
    .sort()
    .map((feature) => {
      const path = `src/features/${feature}/budget.json`
      if (feature === defaultRouteFeature) {
        throw new Error(`${path}: the default route's feature counts as initial and has no group.`)
      }
      let budget
      try {
        budget = JSON.parse(readFileSync(join(frontendRoot, path), 'utf8'))
      } catch (error) {
        throw new Error(`${path} is not JSON: ${error instanceof Error ? error.message : String(error)}`, {
          cause: error,
        })
      }
      if (
        typeof budget?.group !== 'string' ||
        budget.group === '' ||
        !Number.isSafeInteger(budget.gzipBytes) ||
        budget.gzipBytes <= 0
      ) {
        throw new Error(`${path} must read { "group": "<name>", "gzipBytes": <positive integer> }.`)
      }
      return { name: budget.group, prefix: `src/features/${feature}/`, limit: budget.gzipBytes }
    })
  const names = groups.map(({ name }) => name)
  const repeated = names.filter((name, index) => name === 'initial' || names.indexOf(name) !== index)
  if (repeated.length > 0) {
    throw new Error(`Budget group names must be unique and not "initial": ${[...new Set(repeated)].join(', ')}`)
  }
  return groups
}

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

function measure(name, files, limit) {
  const sizes = files.map((file) => ({ file, bytes: gzipBytes(file) }))
  const total = sizes.reduce((sum, { bytes }) => sum + bytes, 0)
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

  const groupFiles = readLazyGroups().map(({ name, prefix, limit }) => {
    const keys = [...staticClosure(manifest, dynamicEntries(manifest, prefix))].filter(
      (key) => !initialKeys.has(key),
    )
    return { name, limit, files: javascriptFiles(manifest, keys) }
  })

  const verdicts = [
    measure('initial', initialFiles, initialBudget),
    ...groupFiles.map(({ name, files, limit }) => measure(name, files, limit)),
  ]

  const attributed = new Set([...initialFiles, ...groupFiles.flatMap(({ files }) => files)])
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
