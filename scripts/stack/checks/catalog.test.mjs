import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { describe, test } from 'node:test'
import { fileURLToPath } from 'node:url'

import { CATALOG_BROWSER_PROBES, CATALOG_PUBLIC_PROBES, checks } from './catalog.mjs'

const repositoryRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..', '..')
const openApi = (name) =>
  JSON.parse(readFileSync(join(repositoryRoot, 'src', 'backend', 'Grimoire.Server', 'openapi', name), 'utf8'))

// Each probe as "GET /template": the probe identifier as {id} and the probe format as {format}.
const templates = (probes) =>
  probes
    .map(
      (path) =>
        `GET ${path
          .replace(/\/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}(?=\/|$)/, '/{id}')
          .replace(/\/rules-support\/formats\/[a-z]+(?=\/|$)/, '/rules-support/formats/{format}')}`,
    )
    .sort()
const documented = (document, prefix) =>
  Object.entries(document.paths)
    .filter(([path]) => path.startsWith(`${prefix}/`))
    .flatMap(([path, operations]) => Object.keys(operations).map((method) => `${method.toUpperCase()} ${path}`))
    .sort()

const response = (status, contentType, body) => ({
  status,
  headers: new Headers({ 'content-type': contentType }),
  json: async () => body,
})
const harness = (answer) => {
  const requests = []
  const context = {
    baseUrl: 'http://stack.test',
    fetch: async (url, init) => {
      requests.push({ url, init })
      return answer(url)
    },
    expect: (condition, message) => {
      if (!condition) throw new Error(message)
    },
  }
  const byName = Object.fromEntries(checks(context).map((check) => [check.name, check.run]))
  return { requests, byName }
}
const BROWSER = 'anonymous browser catalog routes are 401 unauthenticated problems'
const PUBLIC = 'tokenless public catalog routes are 401 errors envelopes'
const problem = () => response(401, 'application/problem+json', { type: 'urn:grimoire:problem:unauthenticated' })
const envelope = () => response(401, 'application/json; charset=utf-8', { errors: { detail: 'unauthenticated' } })

describe('catalog stack checks', () => {
  test('the probes cover every documented catalog read on both transports', () => {
    assert.deepEqual(templates(CATALOG_PUBLIC_PROBES), documented(openApi('grimoire-public.json'), '/api/v1/catalog'))
    assert.deepEqual(templates(CATALOG_BROWSER_PROBES), documented(openApi('grimoire.json'), '/app-api/catalog'))
    assert.equal(new Set(CATALOG_PUBLIC_PROBES).size, 8)
    assert.equal(new Set(CATALOG_BROWSER_PROBES).size, 9)
  })

  test('the probes include the four rules support reads of each transport', () => {
    for (const [probes, prefix] of [
      [CATALOG_PUBLIC_PROBES, '/api/v1/catalog/mtg'],
      [CATALOG_BROWSER_PROBES, '/app-api/catalog/mtg'],
    ]) {
      const listed = templates(probes)
      for (const suffix of [
        '/cards/{id}/rules-support',
        '/rules-support/formats',
        '/rules-support/formats/{format}',
        '/rules-support/formats/{format}/cards',
      ]) {
        assert.ok(listed.includes(`GET ${prefix}${suffix}`), `${prefix}${suffix} is not probed`)
      }
    }
  })

  test('the module answers its two checks in order', () => {
    assert.deepEqual(Object.keys(harness(problem).byName), [BROWSER, PUBLIC])
  })

  test('the browser check probes every browser read anonymously and passes on 401 problems', async () => {
    const { requests, byName } = harness(problem)
    assert.equal(await byName[BROWSER](), CATALOG_BROWSER_PROBES.join(', '))
    assert.deepEqual(requests.map(({ url }) => url), CATALOG_BROWSER_PROBES.map((path) => `http://stack.test${path}`))
    assert.ok(requests.every(({ init }) => init === undefined), 'a catalog probe sent credentials or a body')
  })

  test('the browser check fails on another status, a non-problem, another type, or a leaked catalog state', async () => {
    const cases = [
      [() => response(200, 'application/problem+json', { type: 'urn:grimoire:problem:unauthenticated' }), /status 200/],
      [() => response(401, 'application/json', { type: 'urn:grimoire:problem:unauthenticated' }), /is not a problem/],
      [() => response(401, 'application/problem+json', { type: 'urn:grimoire:problem:forbidden' }), /type "urn:grimoire:problem:forbidden"/],
      [
        () => response(401, 'application/problem+json', { type: 'urn:grimoire:problem:unauthenticated', catalogState: 'ready' }),
        /reveals catalog state/,
      ],
    ]
    for (const [answer, message] of cases) {
      await assert.rejects(harness(answer).byName[BROWSER](), message)
    }
  })

  test('the public check probes every public read and needs a 401 errors envelope', async () => {
    const { requests, byName } = harness(envelope)
    assert.equal(await byName[PUBLIC](), CATALOG_PUBLIC_PROBES.join(', '))
    assert.deepEqual(requests.map(({ url }) => url), CATALOG_PUBLIC_PROBES.map((path) => `http://stack.test${path}`))
    const cases = [
      [() => response(200, 'application/json', { errors: { detail: 'unauthenticated' } }), /status 200/],
      [() => response(401, 'application/json', {}), /body \{\}/],
      [problem, /is not JSON/],
    ]
    for (const [answer, message] of cases) {
      await assert.rejects(harness(answer).byName[PUBLIC](), message)
    }
  })
})
