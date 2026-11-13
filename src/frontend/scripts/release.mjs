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
import { cpSync, existsSync, mkdirSync, readdirSync, rmSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const frontendRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..')
const repositoryRoot = resolve(frontendRoot, '..', '..')
const assetDirectory = 'app-assets'
const shellFile = 'index.html'
const excludedEntries = new Set(['.vite', shellFile])

export function stage(distDir, wwwrootDir) {
  const dist = resolve(distDir)
  const wwwroot = resolve(wwwrootDir)
  if (!existsSync(join(dist, shellFile))) {
    throw new Error(`No ${shellFile} in ${dist}; run the frontend build first.`)
  }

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
