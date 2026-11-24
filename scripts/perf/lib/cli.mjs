// Argument helpers shared by the perf clients. Unit-tested in explain.test.mjs, except
// requireTmpOut, the only one that reads the file system, which decks-perf.test.mjs tests.
import { lstatSync, realpathSync } from 'node:fs'
import { basename, dirname, isAbsolute, join, relative, resolve } from 'node:path'

import { repositoryRoot, VALIDATE_PROFILE } from '../../stack/stack.mjs'

/** True when `path` lies strictly inside `directory` (both absolute). */
function isInside(directory, path) {
  const rest = relative(directory, path)
  return rest !== '' && !rest.startsWith('..') && !isAbsolute(rest)
}

/** `path` with its deepest existing ancestor replaced by that ancestor's real path. */
function realPathOfNearest(path) {
  const missing = []
  let current = path
  for (;;) {
    try {
      lstatSync(current)
      break
    } catch (error) {
      if (error.code !== 'ENOENT' || dirname(current) === current) {
        throw error
      }
      missing.unshift(basename(current))
      current = dirname(current)
    }
  }
  return join(realpathSync(current), ...missing)
}

/**
 * The absolute `--out` path when it lies inside the repository's ignored `.tmp/` directory,
 * both as written (resolved against `cwd`) and once symbolic links are followed; throws
 * otherwise, so a report never lands in tracked files or outside the repository.
 */
export function requireTmpOut(path, { root = repositoryRoot, cwd = process.cwd() } = {}) {
  const tmp = join(root, '.tmp')
  const out = resolve(cwd, String(path))
  let real
  try {
    real = isInside(tmp, out) ? realPathOfNearest(out) : null
  } catch (error) {
    throw new Error(`--out ${JSON.stringify(String(path))} cannot be resolved: ${error.message}`)
  }
  if (real === null || !isInside(realPathOfNearest(tmp), real)) {
    throw new Error(`--out ${JSON.stringify(String(path))} resolves to ${real ?? out}, outside ${tmp}; reports go under the ignored .tmp/ directory.`)
  }
  return out
}

/**
 * The only web origins the perf tools may reach: the grimoire-validate profile's. They sign
 * fresh users in, so any other origin (the grimoire-app stack on 4100 holds real data) is refused.
 */
export const VALIDATE_ORIGINS = Object.freeze([
  ...new Set([new URL(VALIDATE_PROFILE.issuer).origin, new URL(VALIDATE_PROFILE.baseUrl).origin]),
])

/** The origin of `text` when it is a grimoire-validate web origin; throws otherwise. */
export function validateOrigin(text) {
  let url
  try {
    url = new URL(text)
  } catch {
    throw new Error(`--base-url ${JSON.stringify(String(text))} is not a URL.`)
  }
  if (!VALIDATE_ORIGINS.includes(url.origin)) {
    throw new Error(
      `--base-url must be the grimoire-validate web origin (${VALIDATE_ORIGINS.join(' or ')}), not ${url.origin}; ` +
        'the perf tools sign users in and never reach another stack.',
    )
  }
  return url.origin
}

/** `"1,5"` to `[1, 5]`: positive integers, no duplicates. */
export function parsePositiveIntegers(text, label) {
  const values = String(text)
    .split(',')
    .map((part) => part.trim())
    .filter((part) => part !== '')
  if (values.length === 0) {
    throw new Error(`${label} needs at least one value.`)
  }
  const numbers = values.map((part) => {
    if (!/^[0-9]+$/u.test(part) || Number(part) < 1) {
      throw new Error(`${label} value ${JSON.stringify(part)} is not a positive integer.`)
    }
    return Number(part)
  })
  if (new Set(numbers).size !== numbers.length) {
    throw new Error(`${label} repeats a value.`)
  }
  return numbers
}

/** Workloads in plan order, limited to `only` (comma-separated ids) when given; unknown ids throw. */
export function selectWorkloads(workloads, only) {
  if (only === undefined || only === null) {
    return workloads
  }
  const ids = String(only)
    .split(',')
    .map((id) => id.trim())
    .filter((id) => id !== '')
  if (ids.length === 0) {
    throw new Error('--only needs at least one workload id.')
  }
  const known = new Set(workloads.map((workload) => workload.id))
  const unknown = ids.filter((id) => !known.has(id))
  if (unknown.length > 0) {
    throw new Error(`--only names unknown workloads: ${unknown.join(', ')}.`)
  }
  const wanted = new Set(ids)
  return workloads.filter((workload) => wanted.has(workload.id))
}
