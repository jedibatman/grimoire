// Single definition of the same-origin release layout shared by local release
// runs, browser tests, and the target image.
//
//   stage <distDir> <wwwrootDir>  copy a Vite build into an ASP.NET Core web root
//   prepare                       build Vue, publish .NET, and stage into .tmp/target-release
//
// Vite builds with base `/app-assets/`, so `dist/assets/x.js` is referenced as
// `/app-assets/assets/x.js`. The HTML shell goes to the web root and every other
// emitted file goes beneath `app-assets/`. The `.vite/` metadata stays behind.
import { spawnSync } from 'node:child_process'
import { cpSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const frontendRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..')
const repositoryRoot = resolve(frontendRoot, '..', '..')
const assetDirectory = 'app-assets'
const shellFile = 'index.html'
const excludedEntries = new Set(['.vite', shellFile])
const hashedDirectory = 'assets'
const themeBootKey = 'theme-boot.js'

function readManifest(dist) {
  const manifestPath = join(dist, '.vite', 'manifest.json')
  if (!existsSync(manifestPath)) {
    throw new Error(`No ${manifestPath}; build with build.manifest enabled.`)
  }
  return JSON.parse(readFileSync(manifestPath, 'utf8'))
}

/**
 * The server caches every `app-assets/assets/name-HASH.ext` file forever, and a file name alone
 * cannot prove it is content-hashed. Refuse any file there that Vite's manifest did not emit,
 * such as a hand-named file copied from a `public/assets/` folder.
 */
function assertOnlyEmittedHashedFiles(dist, manifest) {
  const emitted = new Set(
    Object.values(manifest).flatMap((chunk) => [chunk.file, ...(chunk.css ?? []), ...(chunk.assets ?? [])]),
  )
  const directory = join(dist, hashedDirectory)
  const strays = existsSync(directory)
    ? readdirSync(directory, { recursive: true, withFileTypes: true })
        .filter((entry) => entry.isFile())
        .map((entry) => `${hashedDirectory}/${join(entry.parentPath, entry.name).slice(directory.length + 1)}`)
        .filter((file) => !emitted.has(file))
    : []
  if (strays.length > 0) {
    throw new Error(`Refusing to stage files Vite did not emit into ${hashedDirectory}/: ${strays.join(', ')}`)
  }
}

/**
 * The theme head script must be a hashed file under `assets/` (so it shares the immutable cache
 * rule) and the shell must load it as a classic script before the module entry, or the first
 * paint uses the wrong palette.
 */
function assertThemeBootLinked(dist, manifest) {
  const file = manifest[themeBootKey]?.file
  if (typeof file !== 'string' || !file.startsWith(`${hashedDirectory}/`) || !file.endsWith('.js')) {
    throw new Error(`The manifest has no hashed ${themeBootKey} under ${hashedDirectory}/.`)
  }
  const shell = readFileSync(join(dist, shellFile), 'utf8')
  const head = shell.slice(0, shell.indexOf('</head>'))
  const bootTag = head.indexOf(`<script src="/${assetDirectory}/${file}"></script>`)
  const moduleTag = head.indexOf('<script type="module"')
  if (bootTag === -1 || moduleTag === -1 || bootTag > moduleTag) {
    throw new Error(`${shellFile} must load /${assetDirectory}/${file} in <head> before the module entry.`)
  }
}

export function stage(distDir, wwwrootDir) {
  const dist = resolve(distDir)
  const wwwroot = resolve(wwwrootDir)
  if (!existsSync(join(dist, shellFile))) {
    throw new Error(`No ${shellFile} in ${dist}; run the frontend build first.`)
  }

  const manifest = readManifest(dist)
  assertOnlyEmittedHashedFiles(dist, manifest)
  assertThemeBootLinked(dist, manifest)

  mkdirSync(wwwroot, { recursive: true })
  rmSync(join(wwwroot, shellFile), { force: true })
  rmSync(join(wwwroot, assetDirectory), { recursive: true, force: true })

  cpSync(join(dist, shellFile), join(wwwroot, shellFile))
  for (const entry of readdirSync(dist)) {
    if (!excludedEntries.has(entry)) {
      cpSync(join(dist, entry), join(wwwroot, assetDirectory, entry), { recursive: true })
    }
  }
}

function run(command, args, cwd) {
  const result = spawnSync(command, args, { cwd, stdio: 'inherit' })
  if (result.status !== 0) {
    throw new Error(`${command} ${args.join(' ')} exited with ${result.status ?? result.signal}`)
  }
}

export function prepare() {
  const output = join(repositoryRoot, '.tmp', 'target-release')
  rmSync(output, { recursive: true, force: true })
  run('pnpm', ['exec', 'vite', 'build'], frontendRoot)
  run(
    'dotnet',
    [
      'publish',
      join(repositoryRoot, 'src', 'backend', 'Grimoire.Server', 'Grimoire.Server.csproj'),
      '-c',
      'Release',
      '-o',
      output,
      '-p:UseAppHost=false',
    ],
    repositoryRoot,
  )
  stage(join(frontendRoot, 'dist'), join(output, 'wwwroot'))
}

function main([command, ...args]) {
  if (command === 'stage' && args.length === 2) {
    stage(args[0], args[1])
    return
  }
  if (command === 'prepare' && args.length === 0) {
    prepare()
    return
  }
  console.error('Usage: release.mjs stage <distDir> <wwwrootDir> | release.mjs prepare')
  process.exitCode = 2
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  try {
    main(process.argv.slice(2))
  } catch (error) {
    console.error(error instanceof Error ? error.message : error)
    process.exitCode = 1
  }
}
