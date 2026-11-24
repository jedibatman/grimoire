#!/usr/bin/env node
// One-time data import: copies the owner's data from a restore-tested backup of the source
// database into the app database, one table group at a time. See README.md in this
// directory for the commands, their refusals, and the owner-operated sequence.
//
// Every Docker call goes through guardRunner (lib/guard.mjs): the source container and its
// volume are only inspected, copied through a read-only mount while stopped, or read in one
// read-only snapshot while running; the tool writes only its own labelled scratch
// containers and volumes and the destination's group tables.
import { createHash, randomBytes, randomUUID } from 'node:crypto'
import { createReadStream } from 'node:fs'
import { resolve } from 'node:path'
import { createInterface } from 'node:readline/promises'
import { fileURLToPath } from 'node:url'

import { checkDockerEndpoint, repositoryRoot } from '../../scripts/stack/stack.mjs'
import { parseArguments, usage } from './lib/args.mjs'
import { Refusal } from './lib/errors.mjs'
import { guardRunner } from './lib/guard.mjs'
import { createRunner } from './lib/runner.mjs'
import { createStore } from './lib/state.mjs'
import { backup, cleanup, discard, importGroup, restoreTest, spotCheck, verify } from './lib/steps.mjs'
import { loadTableMap } from './lib/table-map.mjs'

export const STEPS = {
  backup,
  'restore-test': restoreTest,
  import: importGroup,
  verify,
  'spot-check': spotCheck,
  discard,
  cleanup,
}

function sha256File(path) {
  return new Promise((resolvePromise, reject) => {
    const hash = createHash('sha256')
    createReadStream(path)
      .on('data', (chunk) => hash.update(chunk))
      .on('error', reject)
      .on('end', () => resolvePromise(hash.digest('hex')))
  })
}

async function prompt(message) {
  const readline = createInterface({ input: process.stdin, output: process.stdout })
  try {
    await readline.question(`${message} `)
  } finally {
    readline.close()
  }
}

/** The real dependencies; tests build their own with a fake runner. */
export function realDependencies() {
  const ctx = { source: null, destinations: new Set(), removable: new Set() }
  return {
    runner: guardRunner(createRunner({ cwd: repositoryRoot }), ctx),
    ctx,
    store: createStore(repositoryRoot),
    map: loadTableMap(),
    now: () => new Date(),
    sleep: (milliseconds) => new Promise((resolvePromise) => setTimeout(resolvePromise, milliseconds)),
    log: (message) => console.log(message),
    prompt,
    fetch: (url) => fetch(url),
    randomBytes,
    randomUUID,
    sha256File,
  }
}

/** Runs one command; answers the exit code. */
export async function main(argv, deps = realDependencies(), env = process.env) {
  const parsed = parseArguments(argv)
  if (parsed.error) {
    console.error(`${parsed.error}\n\n${usage}`)
    return 2
  }
  try {
    const context = await deps.runner.exec('docker', ['context', 'show'])
    const endpoint = checkDockerEndpoint(env, context.stdout.trim())
    if (endpoint.length > 0) {
      throw new Refusal('docker_endpoint', endpoint)
    }
    const result = await STEPS[parsed.command](parsed.options, deps)
    return result?.passed === false ? 1 : 0
  } catch (error) {
    if (error instanceof Refusal) {
      console.error(error.message)
      return 2
    }
    console.error(error instanceof Error ? error.message : error)
    return 1
  }
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main(process.argv.slice(2)).then((code) => {
    process.exitCode = code
  })
}
