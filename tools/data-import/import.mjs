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
import { Writable } from 'node:stream'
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

/**
 * Reads one line without echoing it. Input that closes before Enter (no terminal, or a closed
 * pipe) rejects, so an unanswered prompt never passes as done.
 */
export async function readSecret(message, input = process.stdin, output = process.stdout) {
  output.write(`${message} `)
  const silent = new Writable({ write: (_chunk, _encoding, callback) => callback() })
  const readline = createInterface({ input, output: silent, terminal: Boolean(input.isTTY) })
  try {
    return await new Promise((resolvePromise, reject) => {
      readline.once('close', () => reject(new Error('input closed (Ctrl+C, Ctrl+D, or no terminal) before the prompt was answered')))
      readline.question('').then(resolvePromise, reject)
    })
  } finally {
    readline.close()
    output.write('\n')
  }
}

/**
 * Signs in through the app's password-session endpoint, as the app's own API adapter does: it
 * fetches an antiforgery token, then posts the credentials with that token and its cookie.
 * Answers the endpoint's HTTP status.
 */
export async function signIn(baseUrl, email, password, fetchImpl = fetch) {
  const cookies = new Map()
  const keep = (response) => {
    for (const header of response.headers.getSetCookie?.() ?? []) {
      const [pair] = header.split(';')
      const at = pair.indexOf('=')
      cookies.set(pair.slice(0, at).trim(), pair.slice(at + 1))
    }
  }
  const tokenResponse = await fetchImpl(new URL('/app-api/account/antiforgery', baseUrl), { headers: { Accept: 'application/json' } })
  keep(tokenResponse)
  const token = tokenResponse.ok ? await tokenResponse.json().catch(() => null) : null
  if (typeof token?.headerName !== 'string' || typeof token?.token !== 'string') {
    throw new Error(`sign-in: the antiforgery token request answered ${tokenResponse.status} without a token; is the stack ready?`)
  }
  const response = await fetchImpl(new URL('/app-api/account/password-sessions', baseUrl), {
    method: 'POST',
    headers: {
      Accept: 'application/json',
      'Content-Type': 'application/json',
      Cookie: [...cookies].map(([name, value]) => `${name}=${value}`).join('; '),
      Origin: new URL(baseUrl).origin,
      [token.headerName]: token.token,
    },
    body: JSON.stringify({ email, password, remember: false }),
  })
  return response.status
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
    readSecret,
    signIn,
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
