import { createHash, randomBytes } from 'node:crypto'

import type { APIRequestContext, BrowserContext, Page, Response } from '@playwright/test'

import {
  catalogListPath,
  clientCallbackPath,
  expect,
  expectAxeClean,
  expectNoHorizontalOverflow,
  expectSessionCookies,
  readSignInLink,
  realProblem,
  server,
  signIn,
  tabTo,
  test,
  uniqueEmail,
} from './support/fixtures'
import { seedAuthorizationClient } from './support/stack'

// The authorization resume (Task 6.2): an anonymous authorization request is kept in the
// `grimoire_authorize_continuation` cookie, the browser signs in on the "Continue authorization"
// page, and the SPA opens `/openid/authorize/continue` with a full-page `location.assign`, which
// re-sends the request through OpenIddict. Every page here stays on one server origin, so this
// does not exercise cross-site cookie behavior.
const accounts = () => server('accounts')

const continuationCookie = 'grimoire_authorize_continuation'
const continuePath = '/openid/authorize/continue'
const callbackPath = clientCallbackPath

function base64Url(bytes: Buffer): string {
  return bytes.toString('base64url')
}

interface ClientRequest {
  clientId: string
  redirectUri: string
  state: string
  verifier: string
  url: string
}

/** Registers a fresh client on the accounts server and builds an S256 authorization request for it. */
function newClientRequest(): ClientRequest {
  const origin = new URL(accounts()).origin
  const clientId = `e2e-${randomBytes(6).toString('hex')}`
  const redirectUri = `${origin}${callbackPath}`
  seedAuthorizationClient('accounts', { clientId, redirectUri, scopes: ['openid', 'email'] })
  const verifier = base64Url(randomBytes(32))
  const state = base64Url(randomBytes(12))
  const url = new URL('/openid/authorize', origin)
  url.search = new URLSearchParams({
    client_id: clientId,
    redirect_uri: redirectUri,
    response_type: 'code',
    scope: 'openid email',
    state,
    nonce: base64Url(randomBytes(12)),
    code_challenge: base64Url(createHash('sha256').update(verifier).digest()),
    code_challenge_method: 'S256',
  }).toString()
  return { clientId, redirectUri, state, verifier, url: url.href }
}

/** Answers the client's redirect URI locally, so the page lands on a plain page with the code. */
async function serveCallback(page: Page): Promise<void> {
  await page.route((url) => url.pathname === callbackPath, (route) =>
    route.fulfill({
      status: 200,
      contentType: 'text/html',
      body: '<!doctype html><html lang="en"><title>Client</title><main><h1>Client callback</h1></main></html>',
    }),
  )
}

async function continuationCookies(context: BrowserContext) {
  return (await context.cookies()).filter((cookie) => cookie.name === continuationCookie)
}

function expectErrorPageHeaders(response: Response | null): void {
  expect(response?.status()).toBe(400)
  const headers = response?.headers() ?? {}
  expect(headers['content-type']).toContain('text/html')
  expect(headers['cache-control']).toBe('no-store')
  expect(headers['content-security-policy']).toBe("frame-ancestors 'none'")
  expect(headers['referrer-policy']).toBe('no-referrer')
  expect(headers['location']).toBeUndefined()
}

test.describe('authorization error page', () => {
  test('the resume path without a continuation shows the local error page and goes nowhere', async ({ page }) => {
    const url = new URL(continuePath, accounts()).href
    const response = await page.goto(url)

    expectErrorPageHeaders(response)
    expect(page.url()).toBe(url)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('This Sign-In Cannot Continue')
    await expect(page.getByRole('link', { name: 'Go to Grimoire' })).toHaveAttribute('href', '/')
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)
    await expectSessionCookies(page.context(), accounts(), 'none')
  })

  test('an unregistered redirect URI shows the local error page and is never followed', async ({ page }) => {
    const request = newClientRequest()
    const foreign = new URL(request.url)
    foreign.searchParams.set('redirect_uri', 'https://evil.example/callback')

    const response = await page.goto(foreign.href)

    // The request guard fails the test on any request to evil.example.
    expectErrorPageHeaders(response)
    expect(page.url()).toBe(foreign.href)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('This Sign-In Request Is Not Valid')
    await expect(page.locator('body')).not.toContainText('evil.example')
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)
    expect(await continuationCookies(page.context())).toEqual([])
  })
})

test.describe('continue authorization', () => {
  test('an anonymous request resumes after a magic-link sign-in with a full-page navigation', async ({ page }) => {
    const request = newClientRequest()
    await serveCallback(page)

    await page.goto(request.url)

    // Sent to the "Continue authorization" page with the request kept in its own cookie.
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Continue Authorization')
    const logIn = new URL(page.url())
    expect(logIn.pathname).toBe('/users/log-in')
    expect([...logIn.searchParams]).toEqual([['continue', 'authorize']])
    const [cookie] = await continuationCookies(page.context())
    expect(cookie).toMatchObject({ path: continuePath, httpOnly: true, sameSite: 'Lax', secure: false })
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)

    // Validation-error state.
    await page.getByLabel('Email').fill('not an address')
    await page.getByRole('button', { name: 'Email Me A Sign-In Link' }).click()
    await expect(page.locator('#access-email-error')).toHaveText('must have the @ sign and no spaces')
    await expect(page.getByLabel('Email')).toHaveAttribute('aria-invalid', 'true')
    await expect(page.getByLabel('Email')).toBeFocused()
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)

    const email = uniqueEmail('authorize')
    await page.getByLabel('Email').fill(email)
    await page.getByRole('button', { name: 'Email Me A Sign-In Link' }).click()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Check Your Email')
    expect(new URL(page.url()).searchParams.get('returnUrl')).toBe(continuePath)
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)

    await page.goto(await readSignInLink(accounts(), email))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Confirm Sign-In')

    // The resume path is a top-level navigation, which re-sends the authorization request.
    const resumed = page.waitForRequest((sent) => new URL(sent.url()).pathname === continuePath)
    await page.getByRole('button', { name: 'Sign in only this time' }).click()
    expect((await resumed).isNavigationRequest()).toBe(true)
    await page.waitForURL((url) => url.pathname === callbackPath)

    const callback = new URL(page.url())
    expect(callback.origin + callback.pathname).toBe(request.redirectUri)
    expect(callback.searchParams.get('state')).toBe(request.state)
    expect(callback.searchParams.get('error')).toBeNull()
    const code = callback.searchParams.get('code') ?? ''
    expect(code).not.toBe('')

    // The continuation was used and cleared; the browser holds exactly its session cookies.
    expect(await continuationCookies(page.context())).toEqual([])
    await expectSessionCookies(page.context(), accounts(), 'signed-in')

    // The code is real: it redeems once with the verifier.
    const token = await page.request.post(new URL('/oauth/token', accounts()).href, {
      form: {
        grant_type: 'authorization_code',
        client_id: request.clientId,
        code,
        redirect_uri: request.redirectUri,
        code_verifier: request.verifier,
      },
    })
    expect(token.status()).toBe(200)
    expect(Object.keys((await token.json()) as Record<string, unknown>)).toEqual(
      expect.arrayContaining(['access_token', 'id_token']),
    )

    // Going to the resume path again finds nothing to continue.
    await page.goto(new URL(continuePath, accounts()).href)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('This Sign-In Cannot Continue')
  })

  test('a still-signed-in visitor reauthenticates from the Continue Authorization copy and resumes', async ({
    page,
  }) => {
    // The request is kept while anonymous; the browser then signs in elsewhere in the app, so it
    // reaches the Continue Authorization page still signed in, with the request still kept.
    const request = newClientRequest()
    await serveCallback(page)
    await page.goto(request.url)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Continue Authorization')
    const email = uniqueEmail('authorize-signed-in')
    await signIn(page, accounts(), { email })
    expect(await continuationCookies(page.context())).toHaveLength(1)
    const before = (await page.context().cookies()).find((cookie) => cookie.name === 'grimoire_session')?.value
    expect(before).toBeDefined()

    await page.goto(new URL('/users/log-in?continue=authorize', accounts()).href)

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Continue Authorization')
    await expect(page.getByText('An application asked you to sign in again.', { exact: false })).toBeVisible()
    await expect(page.getByLabel('Email')).toHaveValue(email)
    await expect(page.getByLabel('Email')).toHaveJSProperty('readOnly', true)
    await expect(page.getByRole('button', { name: 'Sign Out' })).toBeVisible()
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)

    await page.getByRole('button', { name: 'Email Me A Sign-In Link' }).click()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Check Your Email')
    await page.goto(await readSignInLink(accounts(), email, 2))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Confirm Sign-In')
    // Signed in already: the single reauthentication button, no choice of how long to stay.
    const confirm = page.getByRole('button', { name: 'Sign In', exact: true })
    await expect(confirm).toBeVisible()
    await expect(page.getByRole('button', { name: 'Sign in only this time' })).toHaveCount(0)
    await confirm.click()
    await page.waitForURL((url) => url.pathname === callbackPath)

    // The authorization completed with a code, on a fresh session.
    const callback = new URL(page.url())
    expect(callback.searchParams.get('state')).toBe(request.state)
    expect(callback.searchParams.get('error')).toBeNull()
    expect(callback.searchParams.get('code') ?? '').not.toBe('')
    expect(await continuationCookies(page.context())).toEqual([])
    const after = (await page.context().cookies()).find((cookie) => cookie.name === 'grimoire_session')?.value
    expect(after).toBeDefined()
    expect(after).not.toBe(before)
  })

  test('a refused external sign-in comes back to Continue Authorization with a focused alert', async ({ page }) => {
    // A slug no server configures: the real start route refuses it with a 303. Only the provider
    // list is replaced; the authorization request, the form post, and the redirect are real.
    await page.route('**/app-api/account/session', async (route) => {
      if (route.request().method() !== 'GET') {
        return route.fallback()
      }
      const response = await route.fetch()
      const body = (await response.json()) as Record<string, unknown>
      return route.fulfill({ response, json: { ...body, providers: [{ slug: 'no-such-provider', label: 'Nowhere' }] } })
    })
    const request = newClientRequest()
    await page.goto(request.url)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Continue Authorization')

    const post = page.waitForRequest(
      (sent) => sent.method() === 'POST' && new URL(sent.url()).pathname === '/auth/no-such-provider',
    )
    await page.getByRole('button', { name: 'Continue With Nowhere' }).click()
    const sent = await post
    expect(new URL(sent.url()).search).toBe('?continue=authorize')
    expect(new URLSearchParams(sent.postData() ?? '').get('returnUrl')).toBe(continuePath)
    const refused = await sent.response()
    expect(refused?.status()).toBe(303)
    expect(refused?.headers()['location']).toBe('/users/log-in?reason=external-failed&continue=authorize')

    // The outcome shows once; only `reason` leaves the address, so the mode stays.
    await expect(page).toHaveURL((url) => url.pathname === '/users/log-in' && url.search === '?continue=authorize')
    const outcome = page.getByTestId('sign-in-outcome')
    await expect(outcome).toHaveText('The external identity could not be used to sign in.')
    await expect(outcome).toHaveAttribute('role', 'alert')
    await expect(outcome).toBeFocused()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Continue Authorization')
    // The stored request survives for a retry, and no session was made.
    expect(await continuationCookies(page.context())).toHaveLength(1)
    expect((await page.context().cookies()).map((cookie) => cookie.name)).not.toContain('grimoire_session')
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)
  })

  test('the whole journey works by keyboard alone', async ({ page }) => {
    const request = newClientRequest()
    await serveCallback(page)
    await page.goto(request.url)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Continue Authorization')

    const email = uniqueEmail('authorize-keyboard')
    await tabTo(page, page.getByLabel('Email'))
    await page.keyboard.type(email)
    await tabTo(page, page.getByRole('button', { name: 'Email Me A Sign-In Link' }))
    await page.keyboard.press('Enter')
    const checkEmail = page.getByRole('heading', { level: 1 })
    await expect(checkEmail).toHaveText('Check Your Email')
    await expect(checkEmail).toBeFocused()

    await page.goto(await readSignInLink(accounts(), email))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Confirm Sign-In')
    const once = page.getByRole('button', { name: 'Sign in only this time' })
    await expect(once).toBeVisible()
    await tabTo(page, once)
    await page.keyboard.press('Enter')
    await page.waitForURL((url) => url.pathname === callbackPath)

    const callback = new URL(page.url())
    expect(callback.searchParams.get('state')).toBe(request.state)
    expect(callback.searchParams.get('code') ?? '').not.toBe('')
  })
})

// Decision 18's states, each in Continue Authorization mode: the mode, its copy, and the kept
// request survive each one. Each problem body is a real one from this server, retyped.
test.describe('continue authorization states', () => {
  async function retypedProblem(request: APIRequestContext, status: number, type: string): Promise<string> {
    const unauthenticated = await realProblem(request, new URL(catalogListPath, accounts()).href, 401)
    return JSON.stringify({ ...unauthenticated, status, title: 'Problem', type })
  }

  async function openContinue(page: Page): Promise<void> {
    await page.goto(newClientRequest().url)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Continue Authorization')
  }

  async function expectStillContinuing(page: Page): Promise<void> {
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Continue Authorization')
    expect(new URL(page.url()).searchParams.get('continue')).toBe('authorize')
    expect(await continuationCookies(page.context())).toHaveLength(1)
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)
  }

  for (const [label, status, type, headers, message] of [
    ['rate-limited', 429, 'urn:grimoire:problem:rate-limited', { 'Retry-After': '30' }, 'Too many sign-in requests. Try again in 30 seconds.'],
    ['identity-unavailable', 503, 'urn:grimoire:problem:identity-unavailable', {}, 'Sign-in is unavailable right now. Try again in a moment.'],
  ] as const) {
    test(`a ${label} sign-in request keeps the mode, with an alert`, async ({ page, request }) => {
      const body = await retypedProblem(request, status, type)
      await page.route('**/app-api/account/access-requests', (route) =>
        route.fulfill({ status, headers, contentType: 'application/problem+json', body }),
      )
      await openContinue(page)

      await page.getByLabel('Email').fill(uniqueEmail(`authorize-${label}`))
      await page.getByRole('button', { name: 'Email Me A Sign-In Link' }).click()

      await expect(page.getByTestId('access-error')).toHaveText(message)
      await expectStillContinuing(page)
    })
  }

  test('while session status loads, the page says so, then shows the Continue Authorization copy', async ({
    page,
  }) => {
    let release: () => void = () => undefined
    const released = new Promise<void>((resolve) => {
      release = resolve
    })
    await page.route('**/app-api/account/session', async (route) => {
      if (route.request().method() === 'GET') {
        await released
      }
      await route.fallback()
    })
    const request = newClientRequest()
    await page.goto(request.url)

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Checking Your Session')
    await expect(page.getByText('Checking whether this browser is signed in…')).toBeVisible()
    await expect(page.getByLabel('Email')).toHaveCount(0)
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)

    release()
    await expectStillContinuing(page)
    await expect(page.getByLabel('Email')).toBeVisible()
  })

  test('an invalid or expired sign-in link says so and keeps the request', async ({ page }) => {
    await openContinue(page)
    const email = uniqueEmail('authorize-invalid')
    await page.getByLabel('Email').fill(email)
    await page.getByRole('button', { name: 'Email Me A Sign-In Link' }).click()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Check Your Email')

    // The mailed link with its token altered: the server refuses it as invalid or expired.
    const link = new URL(await readSignInLink(accounts(), email))
    link.pathname = `${link.pathname.slice(0, -4)}xxxx`
    await page.goto(link.href)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Confirm Sign-In')
    await page.getByRole('button', { name: 'Sign in only this time' }).click()

    const alert = page.getByRole('alert')
    await expect(alert).toHaveText('This link is invalid or it has expired. Request a new one.')
    await expect(alert).toBeFocused()
    await expect(page.getByRole('link', { name: 'Request A New Link' })).toBeVisible()
    expect(await continuationCookies(page.context())).toHaveLength(1)
    expect((await page.context().cookies()).map((cookie) => cookie.name)).not.toContain('grimoire_session')
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)
  })
})
