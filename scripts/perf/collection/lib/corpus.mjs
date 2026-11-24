// File helpers for the collection performance client.
import { readFileSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

/** `scripts/perf/collection`: the client, its workloads, and its fixture. */
export const COLLECTION_PERF_DIRECTORY = resolve(dirname(fileURLToPath(import.meta.url)), '..')

export function loadJson(path) {
  return JSON.parse(readFileSync(path, 'utf8'))
}
