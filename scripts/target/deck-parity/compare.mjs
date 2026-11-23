#!/usr/bin/env node
// Compares Phoenix's parser output (reference.exs) with the target parser's
// (tests/Grimoire.Server.IntegrationTests/Decks/DeckImportParityRunnerTests.cs) for
// `migrate-decks-and-import` design Decision 15 ("Parser parity"): rows, issues, ignored lines,
// touched sections, validity, and the source hash of every corpus file. Zero differences pass.
//
//   node scripts/target/deck-parity/compare.mjs \
//     --reference .tmp/deck-parity/reference.json --target .tmp/deck-parity/target.json
//
// Prints each difference with its file and JSON path, then a summary line, and exits 1 on any
// difference or on a file present on only one side. Touched sections are an unordered set in
// Phoenix, so both sides write them sorted and they compare as written.
import { readFileSync } from 'node:fs'
import { parseArgs } from 'node:util'

const { values } = parseArgs({
  options: {
    reference: { type: 'string' },
    target: { type: 'string' },
  },
})
if (!values.reference || !values.target) {
  console.error('usage: compare.mjs --reference <reference.json> --target <target.json>')
  process.exit(64)
}

const load = (path) => {
  const document = JSON.parse(readFileSync(path, 'utf8'))
  return new Map(document.files.map((entry) => [entry.file, entry.result]))
}

/** Appends every difference between two JSON values to `out`, keyed by a JSON path. */
function diff(left, right, path, out) {
  if (Array.isArray(left) && Array.isArray(right)) {
    if (left.length !== right.length) {
      out.push(`${path}: length ${left.length} != ${right.length}`)
    }
    for (let index = 0; index < Math.min(left.length, right.length); index++) {
      diff(left[index], right[index], `${path}[${index}]`, out)
    }
    return
  }
  if (left && right && typeof left === 'object' && typeof right === 'object' && !Array.isArray(left) && !Array.isArray(right)) {
    for (const key of [...new Set([...Object.keys(left), ...Object.keys(right)])].sort()) {
      if (!(key in left) || !(key in right)) {
        out.push(`${path}.${key}: present only in ${key in left ? 'reference' : 'target'}`)
      } else {
        diff(left[key], right[key], `${path}.${key}`, out)
      }
    }
    return
  }
  if (left !== right) {
    out.push(`${path}: ${JSON.stringify(left)?.slice(0, 200)} != ${JSON.stringify(right)?.slice(0, 200)}`)
  }
}

const reference = load(values.reference)
const target = load(values.target)
const differences = []
let differingFiles = 0

for (const file of [...new Set([...reference.keys(), ...target.keys()])].sort()) {
  if (!reference.has(file) || !target.has(file)) {
    differences.push(`${file}: present only in ${reference.has(file) ? 'reference' : 'target'}`)
    differingFiles++
    continue
  }
  const fileDifferences = []
  diff(reference.get(file), target.get(file), '$', fileDifferences)
  if (fileDifferences.length > 0) {
    differingFiles++
    differences.push(...fileDifferences.map((difference) => `${file} ${difference}`))
  }
}

for (const difference of differences) {
  console.log(difference)
}
console.log(
  `deck parser parity: ${reference.size} reference files, ${target.size} target files, ` +
    `${differingFiles} differing files, ${differences.length} differences`,
)
process.exit(differences.length === 0 ? 0 : 1)
