// Loading the catalog corpus and expanding workload entry patterns.
import { readFileSync } from 'node:fs'
import { dirname, isAbsolute, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

/** `scripts/perf/catalog`: the catalog tools, their workloads, and their corpus. */
export const CATALOG_PERF_DIRECTORY = resolve(dirname(fileURLToPath(import.meta.url)), '..', 'catalog')

export function loadJson(path) {
  return JSON.parse(readFileSync(path, 'utf8'))
}

/** Loads a corpus file (absolute, or relative to the working directory) and refuses duplicate ids. */
export function loadCorpus(path) {
  const corpus = loadJson(isAbsolute(path) ? path : resolve(process.cwd(), path))
  const ids = new Set()
  for (const entry of corpus.entries) {
    if (ids.has(entry.id)) {
      throw new Error(`Duplicate corpus entry id ${entry.id}.`)
    }
    ids.add(entry.id)
  }
  return corpus
}

/**
 * Entries a workload names. `show-*` means every entry whose id starts with `show-`, except
 * not-found and malformed-identifier probes, which are not 200 workloads.
 */
export function expandWorkloadEntries(patterns, entries) {
  return patterns.flatMap((pattern) => {
    if (pattern.endsWith('*')) {
      const prefix = pattern.slice(0, -1)
      return entries.filter(
        (entry) => entry.id.startsWith(prefix) && !entry.id.endsWith('-not-found') && !entry.id.endsWith('-malformed-id'),
      )
    }
    const match = entries.filter((entry) => entry.id === pattern)
    if (match.length === 0) {
      throw new Error(`Workload names unknown corpus entry ${pattern}.`)
    }
    return match
  })
}
