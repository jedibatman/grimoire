/// <reference types="node" />
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'

import { describe, expect, it } from 'vitest'

import { isSafeReturnPath, matchLinkTokenPath, nextNavigation, safeReturnPath } from './index'

const vectorsSource = readFileSync(resolve(import.meta.dirname, '../../../../tests/Fixtures/return-path-vectors.json'), 'utf8')

const origin = 'http://grimoire.test'

interface Vector {
  value: string
  accepted: boolean
  linkTokenPath: boolean
  note?: string
}

/** The vectors the .NET tests read too; the rules must not drift between the stacks. */
const shared = JSON.parse(vectorsSource) as { default: string; maxLength: number; vectors: Vector[] }

describe('shared return-path vectors', () => {
  it('has vectors to drive', () => {
    expect(shared.vectors.length).toBeGreaterThan(50)
    expect(shared.default).toBe('/')
  })

  it.each(shared.vectors.map((vector) => [JSON.stringify(vector.value).slice(0, 72), vector] as const))(
    '%s',
    (_label, { value, accepted, linkTokenPath, note }) => {
      expect(isSafeReturnPath(value), note ?? 'accepted').toBe(accepted)
      expect(safeReturnPath(value)).toBe(accepted ? value : shared.default)
      expect(matchLinkTokenPath(value) !== null, note ?? 'linkTokenPath').toBe(linkTokenPath)
    },
  )

  it('keeps the length limit the vectors declare', () => {
    expect(isSafeReturnPath(`/${'a'.repeat(shared.maxLength - 1)}`)).toBe(true)
    expect(isSafeReturnPath(`/${'a'.repeat(shared.maxLength)}`)).toBe(false)
  })
})

describe('return-path validator', () => {
  it.each([
    ['absolute URL', 'https://evil.example/'],
    ['encoded C1 control in the query', '/catalog?q=%C2%85'],
    ['malformed escape in the query', '/catalog?q=%E0%A4'],
    ['token route, mixed case and trailing slash', '/USERS/Log-In/abc/'],
    // Protocol-prefix shapes beyond the shared vectors in tests/Fixtures/return-path-vectors.json.
    ['mixed-case resume path with encoded slashes', '/OpenID%2fauthorize%2Fcontinue'],
    ['oauth prefix through an encoded backslash', '/OAUTH%5cauthorize'],
    ['non-string', 42],
    ['null', null],
  ])('refuses %s', (_name, value) => {
    expect(isSafeReturnPath(value)).toBe(false)
    expect(safeReturnPath(value)).toBe('/')
  })

  it('also refuses whatever the router names as a token route', () => {
    expect(isSafeReturnPath('/somewhere', (path) => path === '/somewhere')).toBe(false)
  })
})

describe('link-token path matcher', () => {
  it('splits before decoding, so %2F stays inside the token segment', () => {
    expect(matchLinkTokenPath('/users/log-in/a%2Fb')).toEqual({
      kind: 'magic-link',
      token: 'a/b',
      confirmPath: '/users/log-in/confirm',
    })
    expect(matchLinkTokenPath('/users/log-in/a/b')).toBeNull()
  })

  it('treats only a literal confirm segment under /users/log-in as the confirm route', () => {
    expect(matchLinkTokenPath('/users/log-in/confirm')).toBeNull()
    expect(matchLinkTokenPath('/users/log-in/CONFIRM/')).toBeNull()
    expect(matchLinkTokenPath('/users/log-in/conf%69rm')?.kind).toBe('magic-link')
    expect(matchLinkTokenPath('/users/external-identities/confirm/confirm')?.token).toBe('confirm')
  })

  it('returns the token undecoded when its segment cannot be decoded', () => {
    expect(matchLinkTokenPath('/users/log-in/%zz')?.token).toBe('%zz')
  })
})

describe('next navigation', () => {
  it('opens only the exact same-origin authorization resume path with location.assign', () => {
    expect(nextNavigation('/openid/authorize/continue', origin)).toEqual({
      kind: 'assign',
      url: `${origin}/openid/authorize/continue`,
    })
  })

  it.each([
    ['/catalog?q=bolt', '/catalog?q=bolt'],
    ['/openid/authorize/continue?x=1', '/'],
    ['/openid/authorize/continue#x', '/'],
    ['/openid/authorize/continue?', '/'],
    ['/openid/authorize/continue/', '/'],
    ['/OpenID/authorize/continue', '/'],
    ['/oauth/authorize/continue', '/'],
    [`${origin}/openid/authorize/continue`, '/'],
    ['//evil.example/openid/authorize/continue', '/'],
    ['/openid/authorize/x/../continue', '/'],
    ['/users/log-in/abc123', '/'],
    [null, '/'],
  ])('routes %s in-app to %s', (next, path) => {
    expect(nextNavigation(next, origin)).toEqual({ kind: 'route', path })
  })
})
