import assert from 'node:assert/strict'
import { describe, it } from 'node:test'

import {
  checkContainer,
  isDeniedContainerName,
  parseJsonLines,
  pickServiceContainer,
  quoteIdent,
  quoteLiteral,
  serviceContainerArgs,
} from './docker.mjs'

const running = { Running: true }
const inspect = (name, labels, extra = {}) => ({ Name: `/${name}`, Config: { Labels: labels }, State: running, Mounts: [], ...extra })
const validate = { 'com.docker.compose.project': 'grimoire-validate' }

describe('container guard', () => {
  it('accepts a running container of the grimoire-validate project', () => {
    assert.deepEqual(checkContainer(inspect('grimoire-validate-db-1', validate)), [])
  })

  it('refuses the day-to-day app project and unlabelled containers', () => {
    assert.ok(
      checkContainer(inspect('grimoire-app-db-1', { 'com.docker.compose.project': 'grimoire-app' })).some((problem) =>
        problem.includes('lacks com.docker.compose.project=grimoire-validate'),
      ),
    )
    assert.equal(checkContainer(inspect('other', {})).length, 1)
  })

  it('refuses stopped, protected-name, protected-project, and protected-volume containers', () => {
    assert.ok(checkContainer({ ...inspect('x', validate), State: { Running: false } }).some((problem) => problem.includes('not running')))
    assert.ok(checkContainer(inspect('grimoire-db-1', validate)).some((problem) => problem.includes('protected grimoire-db-1')))
    assert.ok(checkContainer(inspect('db', { 'com.docker.compose.project': 'grimoire' })).length >= 2)
    const mounted = inspect('db', validate, { Mounts: [{ Name: 'grimoire_postgres-data' }] })
    assert.ok(checkContainer(mounted).some((problem) => problem.includes('protected volume')))
    assert.ok(isDeniedContainerName('grimoire-db-1'))
    assert.ok(isDeniedContainerName('/grimoire-db-1'))
    assert.ok(!isDeniedContainerName('grimoire-validate-db-1'))
  })

  it('accepts labels in the comma-separated form too', () => {
    assert.deepEqual(checkContainer(inspect('db', 'a=b,com.docker.compose.project=grimoire-validate')), [])
  })
})

describe('container lookup by Compose labels', () => {
  it('lists running containers of one service in the grimoire-validate project', () => {
    assert.deepEqual(serviceContainerArgs('db'), [
      'ps',
      '--no-trunc',
      '--filter',
      'label=com.docker.compose.project=grimoire-validate',
      '--filter',
      'label=com.docker.compose.service=db',
      '--format',
      '{{json .}}',
    ])
    assert.ok(!serviceContainerArgs('web').includes('--all'), 'stopped containers are not candidates')
  })

  it('refuses a service the Compose file does not define', () => {
    assert.throws(() => serviceContainerArgs('database'), /unknown service/)
  })

  it('picks the single long-lived container and ignores one-off runs', () => {
    const rows = [
      { ID: 'aaa', Labels: 'com.docker.compose.oneoff=False,com.docker.compose.service=web' },
      { ID: 'bbb', Labels: 'com.docker.compose.oneoff=True,com.docker.compose.service=web' },
    ]
    assert.equal(pickServiceContainer(rows, 'web'), 'aaa')
  })

  it('throws when no container or more than one is running', () => {
    assert.throws(() => pickServiceContainer([], 'db'), /expected one running db container in grimoire-validate, found 0/)
    assert.throws(() => pickServiceContainer([{ ID: 'a', Labels: '' }, { ID: 'b', Labels: '' }], 'db'), /found 2/)
  })
})

describe('SQL quoting and results', () => {
  it('quotes literals and identifiers', () => {
    assert.equal(quoteLiteral("it's"), "'it''s'")
    assert.equal(quoteIdent('we"ird'), '"we""ird"')
  })

  it('parses one JSON document per line', () => {
    assert.deepEqual(parseJsonLines('[1]\n\n{"a": "x\\ny"}\n'), [[1], { a: 'x\ny' }])
  })
})
