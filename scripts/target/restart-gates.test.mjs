import assert from 'node:assert/strict'
import { describe, test } from 'node:test'

import {
  CookieJar,
  DOCUMENTATION_CLIENT_ID,
  LIMITS,
  PERSISTENCE_BUDGET,
  PHASES,
  PROVISIONING_SQL,
  checkProvisioning,
  createReporter,
  diffProvisioning,
  extractSignInToken,
  jwksKeyIds,
  parseProvisioning,
  pkcePair,
  readAuthorizationCode,
  s256,
} from './restart-gates.mjs'

const facts = (overrides = {}) => ({
  credentials: 2,
  activeCredentials: { signing: 1, encryption: 1 },
  credentialRows: 'a'.repeat(32),
  documentationClients: 1,
  clientRows: 'b'.repeat(32),
  dataProtectionKeys: 1,
  dataProtectionKeyIds: 'e'.repeat(32),
  ...overrides,
})

describe('phase order', () => {
  test('persistence before rate limits, and reset last', () => {
    assert.deepEqual(PHASES, ['idempotency', 'persistence', 'rate-limits', 'reset'])
  })

  test('the persistence phase fits one window: owner link plus the pre-restart link', () => {
    // It runs before the rate-limit phase's own target-web restart, so it shares no window
    // with it; its two access requests and one mail per email must still fit on their own.
    assert.deepEqual(PERSISTENCE_BUDGET, { accessRequests: 2, mailsPerEmail: 1 })
    assert.ok(PERSISTENCE_BUDGET.accessRequests < LIMITS.accessRequestsPerMinute)
    assert.ok(PERSISTENCE_BUDGET.mailsPerEmail <= LIMITS.mailsPerEmail)
    assert.ok(PHASES.indexOf('persistence') < PHASES.indexOf('rate-limits'))
  })

  test('the shipped limits leave room for every rate-limit step in one window', () => {
    // owner link + cap fill + other email, then the per-IP fill: the limit must exceed the
    // requests made before the per-IP 429 step.
    assert.ok(LIMITS.accessRequestsPerMinute > 1 + LIMITS.mailsPerEmail + 1)
    // failures + correct password + other email + password after link sign-in
    assert.ok(LIMITS.passwordSessionsPerMinute >= LIMITS.passwordFailuresPerClientAndEmail + 3)
  })
})

describe('PKCE', () => {
  test('matches the RFC 7636 appendix B vector', () => {
    assert.equal(s256('dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk'), 'E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM')
  })

  test('builds a 43-character verifier and its challenge', () => {
    const { verifier, challenge } = pkcePair(() => Buffer.alloc(32, 7))
    assert.equal(verifier.length, 43)
    assert.equal(challenge, s256(verifier))
  })
})

describe('mailed sign-in link', () => {
  const token = 'A'.repeat(21) + '-_' + 'z'.repeat(20)

  test('extracts the token from the message text', () => {
    assert.equal(extractSignInToken(`Visit:\n\nhttp://localhost:4100/users/log-in/${token}\n\nThanks`), token)
  })

  test('ignores other links and wrong lengths', () => {
    assert.equal(extractSignInToken(`http://localhost:4100/users/settings/confirm-email/${token}`), null)
    assert.equal(extractSignInToken(`http://localhost:4100/users/log-in/${token}x`), null)
    assert.equal(extractSignInToken('http://localhost:4100/users/log-in/short'), null)
    assert.equal(extractSignInToken(undefined), null)
  })
})

describe('cookie jar', () => {
  test('keeps name=value pairs and drops attributes', () => {
    const jar = new CookieJar()
    jar.update(['grimoire_session=abc; path=/; httponly; samesite=lax', 'grimoire_antiforgery=def; path=/'])
    assert.equal(jar.header(), 'grimoire_session=abc; grimoire_antiforgery=def')
    assert.deepEqual(jar.names(), ['grimoire_antiforgery', 'grimoire_session'])
  })

  test('replaces a reissued cookie and removes an expired one', () => {
    const jar = new CookieJar()
    jar.update(['grimoire_session=abc; path=/', 'other=1'])
    jar.update(['grimoire_session=xyz; path=/'])
    assert.equal(jar.get('grimoire_session'), 'xyz')
    jar.update(['grimoire_session=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/'])
    jar.update(['other=1; max-age=0'])
    assert.equal(jar.header(), '')
  })

  test('reads Set-Cookie lines from a fetch response and clones independently', () => {
    const headers = new Headers()
    headers.append('Set-Cookie', 'a=1; path=/')
    headers.append('Set-Cookie', 'b=2; path=/')
    const jar = new CookieJar()
    jar.update({ headers })
    const copy = jar.clone()
    jar.update(['a=; max-age=0'])
    assert.equal(jar.header(), 'b=2')
    assert.equal(copy.header(), 'a=1; b=2')
  })
})

describe('provisioning facts', () => {
  test('the query reads digests and counts only, scoped to the documentation client', () => {
    assert.match(PROVISIONING_SQL, new RegExp(DOCUMENTATION_CLIENT_ID))
    assert.doesNotMatch(PROVISIONING_SQL, /protected_material|public_material|ClientSecret|\bxml\b|friendly_name/)
    assert.match(PROVISIONING_SQL, /count\(\*\) FROM grimoire_platform\.data_protection_keys/)
    assert.match(PROVISIONING_SQL, /string_agg\(id::text, ',' ORDER BY id\)/)
    assert.match(PROVISIONING_SQL, /'credentials', \(SELECT count\(\*\) FROM grimoire_identity\.credentials\)/)
  })

  test('parses the psql JSON row', () => {
    const parsed = parseProvisioning(
      '{"credentials" : 2, "activeCredentials" : {"signing" : 1, "encryption" : 1}, "credentialRows" : "x", ' +
        '"documentationClients" : 1, "clientRows" : "y", "dataProtectionKeys" : 1, "dataProtectionKeyIds" : "z"}\n',
    )
    assert.deepEqual(parsed, {
      credentials: 2,
      activeCredentials: { signing: 1, encryption: 1 },
      credentialRows: 'x',
      documentationClients: 1,
      clientRows: 'y',
      dataProtectionKeys: 1,
      dataProtectionKeyIds: 'z',
    })
  })

  test('accepts exactly one active credential per purpose and one documentation client', () => {
    assert.deepEqual(checkProvisioning(facts()), [])
  })

  test('refuses a missing, duplicated, or unexpected credential and a missing or duplicated client', () => {
    assert.match(checkProvisioning(facts({ activeCredentials: { signing: 1 } })).join(), /0 active encryption/)
    assert.match(checkProvisioning(facts({ activeCredentials: { signing: 2, encryption: 1 } })).join(), /2 active signing/)
    assert.match(
      checkProvisioning(facts({ activeCredentials: { signing: 1, encryption: 1, other: 1 } })).join(),
      /unexpected active credential purposes/,
    )
    assert.match(checkProvisioning(facts({ documentationClients: 0 })).join(), /0 documentation clients/)
    assert.match(checkProvisioning(facts({ documentationClients: 2 })).join(), /2 documentation clients/)
  })

  test('a rerun that changes any row or count is named by field', () => {
    assert.deepEqual(diffProvisioning(facts(), facts({ activeCredentials: { encryption: 1, signing: 1 } })), [])
    assert.deepEqual(diffProvisioning(facts(), facts({ credentialRows: 'c'.repeat(32) })), ['credentialRows'])
    assert.deepEqual(diffProvisioning(facts(), facts({ clientRows: 'd'.repeat(32) })), ['clientRows'])
    assert.deepEqual(diffProvisioning(facts(), facts({ credentials: 3 })), ['credentials'])
    assert.deepEqual(diffProvisioning(facts(), facts({ dataProtectionKeys: 2, dataProtectionKeyIds: 'f'.repeat(32) })), [
      'dataProtectionKeys',
      'dataProtectionKeyIds',
    ])
    // A rotation that replaces a key keeps the count but changes the ids.
    assert.deepEqual(diffProvisioning(facts(), facts({ dataProtectionKeyIds: 'f'.repeat(32) })), ['dataProtectionKeyIds'])
    assert.deepEqual(diffProvisioning(facts(), facts({ activeCredentials: { signing: 2, encryption: 1 } })), [
      'activeCredentials',
    ])
  })
})

describe('JWKS key identifiers', () => {
  test('lists every published kid, sorted', () => {
    assert.deepEqual(jwksKeyIds({ keys: [{ kid: 'b' }, { kid: 'a' }, { kty: 'RSA' }] }), ['a', 'b'])
    assert.deepEqual(jwksKeyIds(null), [])
  })
})

describe('authorization redirect', () => {
  const redirectUri = 'http://localhost:4100/api/docs/oauth2-redirect'

  test('reads the code from the registered redirect URI with the same state', () => {
    assert.equal(readAuthorizationCode(`${redirectUri}?code=abc&state=s1&iss=x`, redirectUri, 's1'), 'abc')
  })

  test('refuses another target, an error, a changed state, or no code', () => {
    assert.throws(() => readAuthorizationCode(null, redirectUri, 's1'), /no Location/)
    assert.throws(() => readAuthorizationCode('http://localhost:4100/users/log-in?continue=authorize', redirectUri, 's1'), /not the registered/)
    assert.throws(() => readAuthorizationCode(`${redirectUri}?error=login_required&state=s1`, redirectUri, 's1'), /login_required/)
    assert.throws(() => readAuthorizationCode(`${redirectUri}?code=abc&state=s2`, redirectUri, 's1'), /changed the state/)
    assert.throws(() => readAuthorizationCode(`${redirectUri}?state=s1`, redirectUri, 's1'), /no code/)
  })
})

describe('reporter', () => {
  test('prints each check with its duration and fails fast with the check name', async () => {
    const lines = []
    let clock = 0
    const reporter = createReporter((line) => lines.push(line), () => clock)
    await reporter.phase('phase one', async () => {
      await reporter.check('passes', () => {
        clock += 1500
        return 'detail'
      })
      await assert.rejects(
        reporter.check('fails', () => {
          throw new Error('boom')
        }),
        /restart gate failed: fails: boom/,
      )
    })
    assert.deepEqual(lines, ['\n--- phase one', 'PASS passes (1.5s) - detail', 'FAIL fails (0.0s) - boom', '--- phase one took 1.5s'])
    assert.deepEqual(
      reporter.results.map((result) => result.check ?? result.phase),
      ['passes', 'fails', 'phase one'],
    )
  })
})
