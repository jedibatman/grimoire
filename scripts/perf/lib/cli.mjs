// Argument helpers shared by the catalog perf.mjs and explain.mjs and the collection perf.mjs. Pure; unit-tested in explain.test.mjs.
import { VALIDATE_PROFILE } from '../../stack/stack.mjs'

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
