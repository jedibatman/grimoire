// The collection differential corpus and the requests it stands for. Pure apart from
// `loadCorpus`; unit-tested in collection-parity.test.mjs. `reference.exs` implements the same
// placeholder rules in Elixir, so both sides send the same request for every step.
//
// A corpus is `{ name, prints: { key: { id, ... } }, scenarios: [{ id, covers, steps }] }`. Each
// scenario starts from empty collections for the harness users `a` and `b`, with no saved
// locale. A step is one of:
//   { id, user?, method, path, body? | rawBody?, contentType?, acceptLanguage?, sanction?, note? }
//   { id, user?, action: 'set-locale', locale: 'en-US' | 'en-GB' | null }
//   { id, user?, action: 'sql', sql }   (fixture rows the API cannot create; returns ids)
// `user` defaults to `a`. A request with `body` or `rawBody` sends `Content-Type:
// application/json` unless `contentType` names another value or is `null` (no header).
// `acceptLanguage` defaults to `en-US`; `null` sends no header.
//
// Placeholders:
//   `{print:KEY}` and `{print:KEY:upper}` anywhere in a body, raw body, or SQL string;
//   `{ref:STEP}` and `{ref:STEP:upper}` in a path, the id an earlier step of the same scenario
//   returned (`data.id` of a response, or the lowest id an SQL step inserted);
//   `:'owner'` in SQL, the step user's id as a quoted literal.
import { createHash } from 'node:crypto'
import { readFileSync } from 'node:fs'
import { dirname, isAbsolute, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

export const COLLECTION_PARITY_DIRECTORY = resolve(dirname(fileURLToPath(import.meta.url)), '..')
export const DEFAULT_CORPUS = join(COLLECTION_PARITY_DIRECTORY, 'corpus.json')
export const USERS = ['a', 'b']
export const METHODS = new Set(['GET', 'POST', 'PATCH', 'PUT', 'DELETE'])
export const LOCALES = new Set(['en-US', 'en-GB'])
export const DEFAULT_ACCEPT_LANGUAGE = 'en-US'
export const JSON_CONTENT_TYPE = 'application/json'

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/iu
const PRINT_PLACEHOLDER = /\{print:([a-z0-9_]+)(:upper)?\}/gu
const REF_PLACEHOLDER = /\{ref:([a-z0-9_-]+)(:upper)?\}/gu

// Comparer metadata on scenarios and steps: changing it does not change any request.
const DIGEST_IGNORED_KEYS = new Set(['sanction', 'covers', 'note'])

function sortedValue(value, ignored = new Set()) {
  if (Array.isArray(value)) {
    return value.map((item) => sortedValue(item))
  }
  if (value !== null && typeof value === 'object') {
    return Object.fromEntries(
      Object.keys(value)
        .filter((key) => !ignored.has(key))
        .sort()
        .map((key) => [key, sortedValue(value[key])]),
    )
  }
  return value
}

function digestValue(corpus) {
  const scenarios = (corpus.scenarios ?? []).map((scenario) => ({
    ...sortedValue(scenario, DIGEST_IGNORED_KEYS),
    steps: (scenario.steps ?? []).map((step) => sortedValue(step, DIGEST_IGNORED_KEYS)),
  }))
  return sortedValue({ ...corpus, scenarios })
}

/**
 * SHA-256 of the corpus's request-defining content (keys sorted, comparer metadata dropped).
 * Both sides record it, and the comparer refuses records made from another corpus.
 */
export function corpusDigest(corpus) {
  return createHash('sha256').update(JSON.stringify(digestValue(corpus))).digest('hex')
}

/** The 36-character hyphenated UUID form, either case. */
export function isHyphenatedUuid(value) {
  return typeof value === 'string' && UUID.test(value)
}

export function corpusPath(nameOrPath) {
  if (nameOrPath === undefined || nameOrPath === null || nameOrPath === 'default') {
    return DEFAULT_CORPUS
  }
  return isAbsolute(nameOrPath) ? nameOrPath : resolve(process.cwd(), nameOrPath)
}

export function loadJson(path) {
  return JSON.parse(readFileSync(path, 'utf8'))
}

export function loadCorpus(nameOrPath) {
  const corpus = loadJson(corpusPath(nameOrPath))
  const problems = validateCorpus(corpus)
  if (problems.length > 0) {
    throw new Error(`Corpus problems:\n  - ${problems.join('\n  - ')}`)
  }
  return corpus
}

/** Structural problems with a corpus, empty when it is usable. */
export function validateCorpus(corpus) {
  const problems = []
  const prints = corpus?.prints ?? {}
  for (const [key, print] of Object.entries(prints)) {
    if (!isHyphenatedUuid(print?.id)) {
      problems.push(`print ${key} has no hyphenated UUID id`)
    }
  }
  const scenarioIds = new Set()
  for (const scenario of corpus?.scenarios ?? []) {
    if (typeof scenario?.id !== 'string' || scenarioIds.has(scenario.id)) {
      problems.push(`scenario id ${JSON.stringify(scenario?.id)} is missing or repeated`)
      continue
    }
    scenarioIds.add(scenario.id)
    const stepIds = new Set()
    for (const step of scenario.steps ?? []) {
      const where = `${scenario.id}/${String(step?.id)}`
      if (typeof step?.id !== 'string' || stepIds.has(step.id)) {
        problems.push(`${where}: step id is missing or repeated`)
        continue
      }
      if (!USERS.includes(step.user ?? 'a')) {
        problems.push(`${where}: unknown user ${JSON.stringify(step.user)}`)
      }
      for (const text of templateStrings(step)) {
        for (const [, key] of text.matchAll(PRINT_PLACEHOLDER)) {
          if (!(key in prints)) {
            problems.push(`${where}: unknown print ${key}`)
          }
        }
      }
      if (step.action === 'set-locale') {
        if (step.locale !== null && !LOCALES.has(step.locale)) {
          problems.push(`${where}: locale must be en-US, en-GB, or null`)
        }
      } else if (step.action === 'sql') {
        if (typeof step.sql !== 'string' || !step.sql.includes(":'owner'")) {
          problems.push(`${where}: sql must be a string naming :'owner'`)
        }
      } else if (step.action !== undefined) {
        problems.push(`${where}: unknown action ${JSON.stringify(step.action)}`)
      } else {
        if (!METHODS.has(step.method)) {
          problems.push(`${where}: unknown method ${JSON.stringify(step.method)}`)
        }
        if (typeof step.path !== 'string' || !step.path.startsWith('/api/v1/cards')) {
          problems.push(`${where}: path must start with /api/v1/cards`)
        }
        if ('body' in step && 'rawBody' in step) {
          problems.push(`${where}: body and rawBody are exclusive`)
        }
        for (const [, ref] of String(step.path).matchAll(REF_PLACEHOLDER)) {
          if (!stepIds.has(ref)) {
            problems.push(`${where}: {ref:${ref}} names no earlier step`)
          }
        }
      }
      stepIds.add(step.id)
    }
  }
  return problems
}

function templateStrings(step) {
  const out = []
  const visit = (value) => {
    if (typeof value === 'string') {
      out.push(value)
    } else if (Array.isArray(value)) {
      value.forEach(visit)
    } else if (value !== null && typeof value === 'object') {
      Object.values(value).forEach(visit)
    }
  }
  visit(step.body)
  visit(step.rawBody)
  visit(step.sql)
  return out
}

/** Replaces `{print:KEY}` and `{print:KEY:upper}` in one string. */
export function resolvePrints(text, prints) {
  return text.replace(PRINT_PLACEHOLDER, (_match, key, upper) => {
    const id = prints?.[key]?.id
    if (typeof id !== 'string') {
      throw new Error(`Unknown print placeholder ${key}.`)
    }
    return upper ? id.toUpperCase() : id
  })
}

/** A deep copy of `value` with print placeholders resolved in every string, keys included. */
export function resolveBody(value, prints) {
  if (typeof value === 'string') {
    return resolvePrints(value, prints)
  }
  if (Array.isArray(value)) {
    return value.map((item) => resolveBody(item, prints))
  }
  if (value !== null && typeof value === 'object') {
    return Object.fromEntries(Object.entries(value).map(([key, item]) => [resolvePrints(key, prints), resolveBody(item, prints)]))
  }
  return value
}

/** Replaces `{ref:STEP}` in a path with the id that step returned on this side. */
export function resolvePath(path, refs) {
  return path.replace(REF_PLACEHOLDER, (_match, ref, upper) => {
    const id = refs?.[ref]
    if (typeof id !== 'string') {
      throw new Error(`Step ${ref} returned no id on this side.`)
    }
    return upper ? id.toUpperCase() : id
  })
}

/** The SQL of an `sql` step for `ownerId`. */
export function resolveSql(sql, ownerId, prints) {
  if (!isHyphenatedUuid(ownerId)) {
    throw new Error('The owner id is not a hyphenated UUID.')
  }
  return resolvePrints(sql, prints).replaceAll(":'owner'", `'${ownerId.toLowerCase()}'`)
}

/**
 * The request a step stands for on one side: `{ method, path, headers, body }`, where `body` is
 * the exact text sent (or null) and `headers` holds only content-type and accept-language
 * (authorization and accept are added by the caller).
 */
export function buildRequest(step, { prints, refs }) {
  const headers = {}
  let body = null
  if ('rawBody' in step) {
    body = resolvePrints(step.rawBody, prints)
  } else if ('body' in step) {
    body = JSON.stringify(resolveBody(step.body, prints))
  }
  const contentType = 'contentType' in step ? step.contentType : body === null ? null : JSON_CONTENT_TYPE
  if (contentType !== null && contentType !== undefined) {
    headers['content-type'] = contentType
  }
  const acceptLanguage = 'acceptLanguage' in step ? step.acceptLanguage : DEFAULT_ACCEPT_LANGUAGE
  if (acceptLanguage !== null && acceptLanguage !== undefined) {
    headers['accept-language'] = acceptLanguage
  }
  return { method: step.method, path: resolvePath(step.path, refs), headers, body }
}

/** The id a response stands for: `data.id` of an object body, or null. */
export function responseId(body) {
  const data = body?.data
  return data !== null && typeof data === 'object' && !Array.isArray(data) && typeof data.id === 'string' ? data.id : null
}

/** Every step of every scenario, flattened with its scenario id, in run order. */
export function flattenSteps(corpus) {
  return (corpus.scenarios ?? []).flatMap((scenario) =>
    (scenario.steps ?? []).map((step, index) => ({ scenario: scenario.id, index, step })),
  )
}
