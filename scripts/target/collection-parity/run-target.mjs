#!/usr/bin/env node
// Target side of the collection differential (migrate-collection Task 4.1, design Decision 13).
//
//   node scripts/target/collection-parity/run-target.mjs --out .tmp/collection-parity/run/target.jsonl
//
// Options: --corpus (default corpus.json), --base-url (default http://localhost:4100, the
// target's Identity:Issuer origin), --db-container (default grimoire-target-target-db-1).
//
// Signs in two fresh users (`a` and `b`) with the documentation client's PKCE flow and scope
// `openid cards:read cards:write`, then runs every scenario from empty collections: before each
// one, both users' `cards` rows are deleted and their saved locales cleared. After every step it
// reads both users' state with `state.sql` through `docker exec … psql` on the target database,
// the statement reference.exs runs through Ecto on the parity database. It reads the database
// rather than the API list so the state check does not depend on the code under test.
// `set-locale` and `sql` steps write the same way. Writes one JSON line per step, the shape
// reference.exs writes; no token or cookie is written.
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { parseArgs } from 'node:util'

import { psql, quoteLiteral, requireContainer, TARGET_DATABASE, TARGET_DB_CONTAINER } from '../catalog-parity/lib/docker.mjs'
import { buildRequest, COLLECTION_PARITY_DIRECTORY, corpusDigest, isHyphenatedUuid, loadCorpus, resolveSql, responseId } from './lib/corpus.mjs'
import { ensureFreshToken, send, signIn } from './lib/target-session.mjs'

const { values } = parseArgs({
  options: {
    corpus: { type: 'string' },
    out: { type: 'string' },
    'base-url': { type: 'string', default: 'http://localhost:4100' },
    'db-container': { type: 'string', default: TARGET_DB_CONTAINER },
  },
})
if (!values.out) {
  console.error('usage: run-target.mjs --out <target.jsonl> [--corpus corpus.json] [--base-url <url>] [--db-container <name>]')
  process.exit(64)
}

const corpus = loadCorpus(values.corpus)
const container = values['db-container']
requireContainer(container, { allowParity: false })
const stateSql = readFileSync(join(COLLECTION_PARITY_DIRECTORY, 'state.sql'), 'utf8')

function sql(script, { readOnly }) {
  return psql({ container, database: TARGET_DATABASE, script, readOnly })
}

function readState(userId) {
  return JSON.parse(sql(stateSql.replaceAll(":'owner'", quoteLiteral(userId)), { readOnly: true }).trim())
}

const sessions = {}
for (const key of ['a', 'b']) {
  sessions[key] = await signIn({ baseUrl: values['base-url'], label: `collection-parity-${key}` })
  if (!isHyphenatedUuid(sessions[key].userId)) {
    throw new Error('The target returned a user id that is not a UUID.')
  }
}
const userIds = Object.values(sessions).map((session) => quoteLiteral(session.userId))

function reset() {
  sql(
    `BEGIN;
DELETE FROM cards WHERE user_id IN (${userIds.join(', ')});
UPDATE users SET preferred_locale = NULL WHERE id IN (${userIds.join(', ')});
COMMIT;`,
    { readOnly: false },
  )
}

const lines = []
const write = (record) => lines.push(JSON.stringify(record))
const now = new Date()
write({
  kind: 'session',
  side: 'target',
  corpus: corpus.name,
  corpus_digest: corpusDigest(corpus),
  utc_date: now.toISOString().slice(0, 10),
  generated_at: now.toISOString(),
  base_url: values['base-url'],
  scope: sessions.a.token.scope,
  users: Object.fromEntries(Object.entries(sessions).map(([key, session]) => [key, session.userId])),
})

let count = 0
for (const scenario of corpus.scenarios) {
  reset()
  const refs = {}
  for (const [index, step] of scenario.steps.entries()) {
    const userKey = step.user ?? 'a'
    const session = await ensureFreshToken(sessions[userKey])
    let record
    let refId = null
    if (step.action === 'set-locale') {
      const locale = step.locale === null ? 'NULL' : quoteLiteral(step.locale)
      sql(`UPDATE users SET preferred_locale = ${locale} WHERE id = ${quoteLiteral(session.userId)};`, { readOnly: false })
      record = { user: userKey, action: 'set-locale', locale: step.locale }
    } else if (step.action === 'sql') {
      const output = sql(resolveSql(step.sql, session.userId, corpus.prints), { readOnly: false })
      const ids = output
        .split('\n')
        .map((line) => line.trim())
        .filter((line) => isHyphenatedUuid(line))
        .sort()
      refId = ids[0] ?? null
      record = { user: userKey, action: 'sql', inserted: ids.length }
    } else {
      record = { user: userKey, action: 'request', method: step.method }
      let request
      try {
        request = buildRequest(step, { prints: corpus.prints, refs })
      } catch (error) {
        record = { ...record, path: step.path, status: null, harness_error: error.message }
      }
      if (request) {
        const response = await send(session, request)
        record = {
          ...record,
          path: request.path,
          status: response.status,
          location: response.location,
          content_type: response.contentType,
          body: response.body,
        }
        refId = responseId(response.body)
      }
    }
    const state = { a: readState(sessions.a.userId), b: readState(sessions.b.userId) }
    write({ kind: 'step', scenario: scenario.id, step: step.id, index, ...record, ref_id: refId, state })
    if (refId !== null) {
      refs[step.id] = refId
    }
    count += 1
  }
}
reset()
write({ kind: 'result', side: 'target', steps: count })

const out = resolve(values.out)
mkdirSync(dirname(out), { recursive: true })
writeFileSync(out, `${lines.join('\n')}\n`)
console.log(`Wrote ${String(count)} steps to ${out}.`)
