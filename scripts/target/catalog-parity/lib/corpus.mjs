// Loading corpora and expanding workload entry patterns.
import { readFileSync } from 'node:fs'
import { dirname, isAbsolute, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

export const PARITY_DIRECTORY = resolve(dirname(fileURLToPath(import.meta.url)), '..')

/** `full`, `canonical`, or a path to a corpus JSON file. */
export function corpusPath(nameOrPath) {
  if (nameOrPath === 'full' || nameOrPath === 'canonical') {
    return join(PARITY_DIRECTORY, `corpus.${nameOrPath}.json`)
  }
  return isAbsolute(nameOrPath) ? nameOrPath : resolve(process.cwd(), nameOrPath)
}

export function loadJson(path) {
  return JSON.parse(readFileSync(path, 'utf8'))
}

export function loadCorpus(nameOrPath) {
  const corpus = loadJson(corpusPath(nameOrPath))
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
 * Entries a workload names. `show-*` means every entry whose id starts with `show-`, except the
 * not-found and malformed-identifier probes, which are not 200 workloads. Mirrors `expand/2` in
 * reference.exs.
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
