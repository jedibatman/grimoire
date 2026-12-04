#!/usr/bin/env node
// Proves that CI's integration shards together ran every integration test exactly once.
// Node only, no dependencies.
//
//   check-integration-shards.mjs --listing <listing.json> <shard-report.xml>...
//
// The listing is `dotnet test --project tests/Grimoire.Server.IntegrationTests --no-build
// --list-tests json`, unfiltered; each report is one shard's xUnit v3 XML report. A test is keyed
// by its display name cut at the first `(` (Namespace.Class.Method for every test in the
// assembly), because one name can repeat across theory rows and a row's arguments can carry a
// fresh GUID per discovery. The check fails when a key's count across the reports differs from
// the listing's, or when a key appears in more than one shard.
// The design is openspec/changes/track-and-shorten-validation/design.md, Decision 13.

import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const ENTITIES = { quot: '"', apos: "'", amp: '&', lt: '<', gt: '>' }

/** Replaces XML character and entity references, as an attribute value carries them. */
export function unescapeXml(text) {
  return text.replace(/&(#x[0-9a-fA-F]+|#[0-9]+|quot|apos|amp|lt|gt);/gu, (_, reference) => {
    if (reference.startsWith('#x')) return String.fromCodePoint(Number.parseInt(reference.slice(2), 16))
    if (reference.startsWith('#')) return String.fromCodePoint(Number.parseInt(reference.slice(1), 10))
    return ENTITIES[reference]
  })
}

/** A test's key: its display name up to the first `(`. */
export function testKey(displayName) {
  const open = displayName.indexOf('(')
  return (open === -1 ? displayName : displayName.slice(0, open)).trim()
}

function count(names) {
  const counts = new Map()
  for (const name of names) {
    const key = testKey(name)
    counts.set(key, (counts.get(key) ?? 0) + 1)
  }
  return counts
}

/** Counts per key in a `--list-tests json` listing. */
export function listingCounts(text) {
  const listing = JSON.parse(text)
  if (!Array.isArray(listing?.testContainers)) {
    throw new Error('the listing has no testContainers')
  }
  return count(listing.testContainers.flatMap((container) => (container.tests ?? []).map((test) => test.displayName)))
}

/** Counts per key of the `<test>` elements in an xUnit v3 XML report. */
export function reportCounts(xml) {
  const names = []
  // Attribute values are quoted and escape `"`, so a `>` inside one cannot end the element.
  for (const element of xml.matchAll(/<test((?:\s+[\w:.-]+\s*=\s*"[^"]*")*)\s*\/?>/gu)) {
    const name = /\sname\s*=\s*"([^"]*)"/u.exec(element[1])
    if (!name) throw new Error(`a <test> element has no name: ${element[0].slice(0, 200)}`)
    names.push(unescapeXml(name[1]))
  }
  return count(names)
}

/**
 * Compares the shards with the listing. `shards` maps a shard's name to its counts. Returns one
 * line per problem, in key order, and the totals.
 */
export function compareShards(listing, shards) {
  const problems = []
  const keys = new Set(listing.keys())
  for (const counts of shards.values()) for (const key of counts.keys()) keys.add(key)
  let listed = 0
  let ran = 0
  for (const key of [...keys].sort()) {
    const expected = listing.get(key) ?? 0
    const holders = [...shards].filter(([, counts]) => counts.has(key))
    const actual = holders.reduce((sum, [, counts]) => sum + counts.get(key), 0)
    listed += expected
    ran += actual
    if (holders.length > 1) {
      problems.push(`${key}: in ${holders.length} shards (${holders.map(([name]) => name).join(', ')})`)
    }
    if (actual !== expected) {
      problems.push(`${key}: listed ${expected}, ran ${actual}`)
    }
  }
  return { problems, listed, ran, keys: keys.size }
}

export function parseArguments(argv) {
  let listing
  const reports = []
  for (let index = 0; index < argv.length; index += 1) {
    if (argv[index] === '--listing') {
      listing = argv[index + 1]
      index += 1
      if (listing === undefined) throw new Error('--listing needs a file')
    } else if (argv[index].startsWith('--')) {
      throw new Error(`unknown argument "${argv[index]}"`)
    } else {
      reports.push(argv[index])
    }
  }
  if (listing === undefined || reports.length === 0) {
    throw new Error('usage: check-integration-shards.mjs --listing <listing.json> <shard-report.xml>...')
  }
  return { listing, reports }
}

/**
 * Runs the check; returns the exit code (0 when every test ran exactly once, 1 otherwise). A file
 * that cannot be read, such as the report of a shard that uploaded nothing, throws, naming it.
 */
export function main(argv = process.argv.slice(2), { read: readRaw = (file) => readFileSync(file, 'utf8'), print = console.log } = {}) {
  const { listing, reports } = parseArguments(argv)
  const read = (file) => {
    try {
      return readRaw(file)
    } catch (error) {
      throw new Error(`cannot read ${file}: ${error?.code ?? error?.message ?? error}`)
    }
  }
  // Named by position as well as path, so a report passed twice counts twice.
  const shards = new Map(reports.map((file, index) => [`#${index + 1} ${file}`, reportCounts(read(file))]))
  const result = compareShards(listingCounts(read(listing)), shards)
  for (const problem of result.problems) print(problem)
  print(
    result.problems.length === 0
      ? `${reports.length} shards ran ${result.ran} tests under ${result.keys} names, matching the listing`
      : `${result.problems.length} problems: the listing has ${result.listed} tests, the ${reports.length} shards ran ${result.ran}`,
  )
  return result.problems.length === 0 ? 0 : 1
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  try {
    process.exitCode = main()
  } catch (error) {
    console.error(error instanceof Error ? error.message : String(error))
    process.exitCode = 2
  }
}
