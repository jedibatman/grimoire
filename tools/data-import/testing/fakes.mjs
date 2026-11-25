// Test doubles: a recording runner and a scripted Docker world, so no test starts a process.
import { mkdtempSync, readFileSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'

import { guardRunner } from '../lib/guard.mjs'
import { ADJUSTMENTS_PREFIX, CLIENTS_SQL, ISSUERS_SQL, SOURCE_COLUMNS_SQL, TABLE_LIST_SQL } from '../lib/sql.mjs'
import { createStore } from '../lib/state.mjs'
import { loadTableMap } from '../lib/table-map.mjs'

const ok = { status: 0, stdout: '', stderr: '' }

/** A runner that records every call and answers through `handler(call)`. */
export function fakeRunner(handler) {
  const calls = []
  return {
    calls,
    async exec(command, args, options = {}) {
      const call = { kind: 'exec', command, args, input: options.input, stdoutFile: options.stdoutFile }
      calls.push(call)
      const result = { ...ok, ...((await handler(call)) ?? {}) }
      if (options.stdoutFile) {
        if (result.status === 0) {
          writeFileSync(options.stdoutFile, result.stdout, { flag: 'wx' })
        }
        return { ...result, stdout: '' }
      }
      return result
    },
    openSession(command, args) {
      const call = { kind: 'session', command, args, queries: [], closed: false }
      calls.push(call)
      return {
        async query(sql) {
          call.queries.push(sql)
          const result = { ...ok, ...((await handler({ kind: 'query', session: call, sql })) ?? {}) }
          if (result.status !== 0) {
            throw new Error(result.stderr)
          }
          return result.stdout
        },
        async close() {
          call.closed = true
          return { status: 0, stderr: '' }
        },
      }
    },
    async stream(command, args, parts) {
      const call = { kind: 'stream', command, args, parts }
      calls.push(call)
      return { ...ok, ...((await handler(call)) ?? {}) }
    },
  }
}

const SOURCE_SCHEMA = JSON.parse(readFileSync(new URL('./source-schema.json', import.meta.url), 'utf8')).tables

export const SOURCE = Object.freeze({
  name: 'grimoire-db-1',
  id: 'a1'.repeat(32),
  image: `sha256:${'b2'.repeat(32)}`,
  volume: 'grimoire_postgres-data',
  startedAt: '2026-11-23T16:43:20.000000000Z',
  finishedAt: '2026-11-23T16:43:43.000000000Z',
})

export const DB_CONTAINER = 'dbcontainer1'
export const MARKER_ID = '0b5a2c1e-1111-4222-8333-444455556666'

/** The source's `docker inspect` entry for a given state. */
export function sourceInspect({ running = false, project = 'grimoire', startedAt = SOURCE.startedAt, finishedAt = SOURCE.finishedAt, name = SOURCE.name } = {}) {
  return {
    Id: SOURCE.id,
    Name: `/${name}`,
    Image: SOURCE.image,
    State: { Status: running ? 'running' : 'exited', Running: running, StartedAt: startedAt, FinishedAt: finishedAt },
    Config: { Env: ['POSTGRES_USER=postgres', 'PGDATA=/var/lib/postgresql/data'], Labels: { 'com.docker.compose.project': project } },
    Mounts: [{ Type: 'volume', Name: SOURCE.volume, Destination: '/var/lib/postgresql/data' }],
  }
}

function composeContainer(service, state, status, id = `${service}container1`) {
  return { service, ID: id, State: state, Status: status }
}

/** Sets one Compose service's container state, for example `setService(world, 'web', 'running')`. */
export function setService(world, service, state) {
  const container = world.containers.find((candidate) => candidate.service === service)
  container.State = state
  container.Status = state === 'running' ? 'Up 1 second' : 'Exited (0) 1 second ago'
}

/** A scripted Docker world: one source, its restored copy, and the grimoire-validate destination. */
export function fakeWorld(overrides = {}) {
  const map = loadTableMap()
  const counts = {}
  for (const table of SOURCE_SCHEMA) {
    counts[`public.${table.table}`] = 0
  }
  Object.assign(counts, { 'public.users': 2, 'public.external_identities': 1, 'public.catalog_prints': 3, 'public.cards': 4, 'public.oauth_clients': 1 })
  const appColumns = Object.fromEntries(
    map.tables.map((entry) => [
      entry.app,
      [...entry.columns.map(([, app]) => app), ...entry.appOnly].map((name) => ({ name, type: 'text' })),
    ]),
  )
  const world = {
    map,
    project: 'grimoire-validate',
    events: [],
    inspects: [sourceInspect()],
    sourceSchema: SOURCE_SCHEMA.map((table) => ({ schema: 'public', ...table })),
    counts,
    restoredCounts: null,
    missing: [],
    rehearsalRows: 1,
    sourceDigests: {},
    containers: [
      composeContainer('db', 'running', 'Up 5 minutes', DB_CONTAINER),
      composeContainer('migrate', 'exited', 'Exited (0) 4 minutes ago'),
      composeContainer('web', 'exited', 'Exited (0) 1 minute ago'),
      composeContainer('worker', 'exited', 'Exited (0) 1 minute ago'),
    ],
    facts: {
      user: 'grimoire_migrator',
      superuser: false,
      serverIdentity: '7412345678901234567',
      database: 'grimoire',
      marker: { markerId: MARKER_ID, serverIdentity: '7412345678901234567', database: 'grimoire', manifestVersion: 'v1' },
      shapeVersions: { catalog: 'v1', collection: 'v1', decks: 'v1', analytics: 'v1', rules: 'v1' },
      otherSessions: 0,
    },
    // The adjustment rows the import session prints ({ table, column, action, key }); dropped
    // rows are left out of the destination's counts.
    adjustments: [],
    rows: Object.fromEntries(map.tables.map((entry) => [entry.app, 0])),
    appColumns,
    destinationDigests: {},
    issuers: { 'https://issuer.example.test': 1 },
    collection: { source: { u1: [4, 2] }, destination: { u1: [4, 2] } },
    signIn: [],
    streamResult: null,
    streamed: false,
    factsFailuresAfterStream: 0,
    discardResult: null,
    scratchContainers: [],
    scratchVolumes: [],
    ...overrides,
  }
  let inspectIndex = 0

  const sourceAnswer = (sql) => {
    const text = sql.replace(/;\s*$/, '')
    if (text === 'BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY' || text === 'ROLLBACK') {
      return ''
    }
    if (text === 'SELECT pg_export_snapshot()') {
      return '00000003-0000001B-1'
    }
    if (text === TABLE_LIST_SQL) {
      return world.sourceSchema.map((table) => `${table.schema}\t${table.table}`).join('\n')
    }
    const count = /^SELECT count\(\*\) FROM "([^"]+)"\."([^"]+)"$/.exec(text)
    if (count) {
      return String(world.counts[`${count[1]}.${count[2]}`])
    }
    if (text === SOURCE_COLUMNS_SQL) {
      return JSON.stringify(world.sourceSchema)
    }
    if (text === CLIENTS_SQL) {
      return JSON.stringify([{ id: 'c1', name: 'personal', redirectUris: ['http://localhost/callback'] }])
    }
    if (text.startsWith('SELECT json_build_array(') || text === "SELECT '[]'::json") {
      return JSON.stringify(world.missing)
    }
    if (text.includes('md5(ROW(')) {
      const table = /FROM public\."([^"]+)" AS t/.exec(text)[1]
      // A digest that replays dropped keys counts that many fewer rows.
      const dropped = /WHERE .*NOT \(t\."[^"]+"[^=]*= ANY\(ARRAY\[([^\]]*)\]::text\[\]\)\)/.exec(text)
      const left = world.counts[`public.${table}`] - (dropped ? dropped[1].split(', ').length : 0)
      return world.sourceDigests[table] ?? `${left} ${'0'.repeat(32)}`
    }
    if (text.includes('json_build_array(s.c, s.g)')) {
      return JSON.stringify(world.collection.source)
    }
    if (text.includes('CREATE EXTENSION IF NOT EXISTS pgcrypto')) {
      return Array.from({ length: world.rehearsalRows }, () => '1').join('\n')
    }
    throw new Error(`fake source cannot answer ${text.slice(0, 80)}`)
  }

  const restoredAnswer = (sql) => {
    const count = /^SELECT count\(\*\) FROM "([^"]+)"\."([^"]+)";?\s*$/.exec(sql)
    if (count && world.restoredCounts) {
      return String(world.restoredCounts[`${count[1]}.${count[2]}`])
    }
    return sourceAnswer(sql)
  }

  const destinationAnswer = (input) => {
    const sql = input.replace(/;\s*$/, '')
    if (sql.startsWith("SELECT json_build_object(\n'user'")) {
      if (world.streamed && world.factsFailuresAfterStream > 0) {
        world.factsFailuresAfterStream -= 1
        return { status: 2, stderr: 'psql: error: connection to server lost' }
      }
      const tables = [...sql.matchAll(/'([a-z_]+)', json_build_object\('rows'/g)].map((match) => match[1])
      return {
        stdout: JSON.stringify({
          ...world.facts,
          tables: Object.fromEntries(tables.map((table) => [table, { rows: world.rows[table], columns: world.appColumns[table] }])),
        }),
      }
    }
    if (sql.includes('md5(ROW(')) {
      const table = /FROM public\."([^"]+)" AS t/.exec(sql)[1]
      return { stdout: world.destinationDigests[table] ?? `${world.rows[table]} ${'0'.repeat(32)}` }
    }
    if (sql === ISSUERS_SQL) {
      return { stdout: JSON.stringify(world.issuers) }
    }
    if (sql.includes('json_build_array(s.c, s.g)')) {
      return { stdout: JSON.stringify(world.collection.destination) }
    }
    if (sql.startsWith("SELECT json_build_object('found'")) {
      return { stdout: JSON.stringify(world.signInStates.shift()) }
    }
    if (sql.includes('DELETE FROM')) {
      if (world.discardResult) {
        return world.discardResult
      }
      for (const match of sql.matchAll(/DELETE FROM public\."([^"]+)"/g)) {
        world.rows[match[1]] = 0
      }
      return {}
    }
    throw new Error(`fake destination cannot answer ${sql.slice(0, 80)}`)
  }

  const handler = (call) => {
    world.events.push(call.kind === 'query' ? `query ${call.sql.slice(0, 40)}` : `${call.kind} ${call.args.slice(0, 2).join(' ')}`)
    if (call.kind === 'query') {
      return { stdout: sourceAnswer(call.sql) }
    }
    if (call.kind === 'stream') {
      world.streamed = true
      if (typeof world.streamResult === 'function') {
        return world.streamResult(call)
      }
      if (world.streamResult) {
        return world.streamResult
      }
      for (const part of call.parts) {
        if (typeof part !== 'string') {
          const table = /FROM public\."([^"]+)" AS t/.exec(part.args.at(-1))[1]
          const entry = map.tables.find((candidate) => candidate.source === table)
          const dropped = world.adjustments.filter((row) => row.table === entry.app && row.action === 'dropped').length
          world.rows[entry.app] = world.counts[`public.${table}`] - dropped
        }
      }
      return { stdout: `${ADJUSTMENTS_PREFIX}${JSON.stringify(world.adjustments)}\n` }
    }
    const [verb, sub] = call.args
    if (verb === 'context') {
      return { stdout: 'default\n' }
    }
    if (verb === 'inspect') {
      const inspect = world.inspects[Math.min(inspectIndex, world.inspects.length - 1)]
      inspectIndex += 1
      return { stdout: JSON.stringify([inspect]) }
    }
    if (verb === 'ps') {
      const filter = call.args[call.args.indexOf('--filter') + 1]
      if (filter === 'label=grimoire.import=disposable') {
        return { stdout: world.scratchContainers.map((container) => JSON.stringify(container)).join('\n') }
      }
      return {
        stdout: world.containers
          .map(({ service, ...container }) =>
            JSON.stringify({
              ...container,
              Names: `${world.project}-${service}-1`,
              Labels: `com.docker.compose.project=${world.project},com.docker.compose.service=${service}`,
            }),
          )
          .join('\n'),
      }
    }
    if (verb === 'volume' && sub === 'ls') {
      return { stdout: world.scratchVolumes.map((volume) => JSON.stringify(volume)).join('\n') }
    }
    if (verb === 'exec') {
      const container = call.args.find((arg) => arg === DB_CONTAINER || arg.startsWith('grimoire-import-'))
      if (container === DB_CONTAINER) {
        return destinationAnswer(call.input)
      }
      if (call.args.includes('pg_dump')) {
        return { stdout: 'PGDMP-fake-dump' }
      }
      if (call.args.includes('psql') && call.input !== undefined) {
        const answer = container?.includes('-source-') ? restoredAnswer(call.input) : sourceAnswer(call.input)
        return { stdout: answer }
      }
      return {}
    }
    return {}
  }
  return { world, handler }
}

/** Steps' dependencies over a fake world, with a fresh temporary store. */
export function fakeDependencies(world, handler, { root = mkdtempSync(join(tmpdir(), 'data-import-')), times } = {}) {
  const ctx = { source: null, destinations: new Set(), removable: new Set() }
  const raw = fakeRunner(handler)
  const logs = []
  const prompts = []
  const signIns = []
  let clock = 0
  const instants = times ?? ['2026-11-24T10:00:00.000Z']
  return {
    raw,
    logs,
    prompts,
    signIns,
    root,
    deps: {
      runner: guardRunner(raw, ctx),
      ctx,
      store: createStore(root),
      map: world.map,
      now: () => new Date(instants[Math.min(clock++, instants.length - 1)]),
      sleep: async () => {},
      log: (message) => logs.push(message),
      readSecret: async (message) => {
        prompts.push(message)
        if (world.secretClosed) {
          throw new Error('input closed (Ctrl+C, Ctrl+D, or no terminal) before the prompt was answered')
        }
        return 'owner-password'
      },
      signIn: async (baseUrl, email, password) => {
        signIns.push({ baseUrl, email, password })
        return world.signInStatus ?? 200
      },
      fetch: async () => ({ status: 200, json: async () => world.readiness ?? { status: 'ready', catalog: { state: 'available' } } }),
      randomBytes: (size) => Buffer.alloc(size, 7),
      randomUUID: () => 'import-0001',
      sha256File: async (path) => (readFileSync(path, 'utf8').length > 0 ? 'f'.repeat(64) : 'e'.repeat(64)),
    },
  }
}
