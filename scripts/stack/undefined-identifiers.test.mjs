// Every stack, perf, and operations-evidence script references only names it defines,
// imports, or gets from Node. `node --check` parses a module but cannot see an undefined
// identifier, which only throws when its code path runs (for example, deep inside verify).
// This runs ESLint's `no-undef` rule through the frontend's installed ESLint; the scripts
// themselves stay dependency-free.
import assert from 'node:assert/strict'
import { readdirSync, readFileSync } from 'node:fs'
import { createRequire } from 'node:module'
import { dirname, join, relative } from 'node:path'
import { test } from 'node:test'
import { fileURLToPath, pathToFileURL } from 'node:url'

const repositoryRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')
export const CHECKED_DIRECTORIES = ['scripts/stack', 'scripts/perf', 'scripts/operations-evidence']

function moduleFiles(directory) {
  const files = []
  for (const entry of readdirSync(directory, { withFileTypes: true })) {
    const path = join(directory, entry.name)
    if (entry.isDirectory()) {
      files.push(...moduleFiles(path))
    } else if (entry.name.endsWith('.mjs')) {
      files.push(path)
    }
  }
  return files
}

async function loadLinter() {
  const frontendRequire = createRequire(join(repositoryRoot, 'src', 'frontend', 'package.json'))
  let eslintPath
  let globalsPath
  try {
    eslintPath = frontendRequire.resolve('eslint')
    globalsPath = frontendRequire.resolve('globals')
  } catch {
    assert.fail('run pnpm install first: the undefined-identifier check needs the frontend ESLint')
  }
  const { Linter } = await import(pathToFileURL(eslintPath).href)
  const globals = (await import(pathToFileURL(globalsPath).href)).default
  return { linter: new Linter({ configType: 'flat' }), globals }
}

/** `no-undef` problems in `source`, as `line:column message` strings. */
export function undefinedIdentifiers(linter, globals, source, filename) {
  const config = [
    {
      languageOptions: { ecmaVersion: 'latest', sourceType: 'module', globals: { ...globals.node } },
      rules: { 'no-undef': 'error' },
    },
  ]
  return linter.verify(source, config, filename).map((message) => `${message.line}:${message.column} ${message.message}`)
}

test('the check catches an undefined identifier inside a function body', async () => {
  const { linter, globals } = await loadLinter()
  const problems = undefinedIdentifiers(
    linter,
    globals,
    "const cacheVolume = 'x'\nexport function verify() { return [cacheVolume, CACHE_VOLUME] }\n",
    'sample.mjs',
  )
  assert.deepEqual(problems, ["2:49 'CACHE_VOLUME' is not defined."])
})

test('the stack, perf, and operations-evidence scripts reference no undefined identifier', async () => {
  const { linter, globals } = await loadLinter()
  const files = CHECKED_DIRECTORIES.flatMap((directory) => moduleFiles(join(repositoryRoot, directory)))
  assert.ok(files.some((file) => file.endsWith(join('scripts', 'stack', 'stack.mjs'))))
  const problems = files.flatMap((file) =>
    undefinedIdentifiers(linter, globals, readFileSync(file, 'utf8'), file).map(
      (problem) => `${relative(repositoryRoot, file)}:${problem}`,
    ),
  )
  assert.deepEqual(problems, [])
})
