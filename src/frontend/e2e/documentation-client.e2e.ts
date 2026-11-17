import { createHash, randomBytes } from 'node:crypto'

import type { BrowserContext, Page } from '@playwright/test'

import {
  expect,
  expectAxeClean,
  expectNoClientSecrets,
  expectNoHorizontalOverflow,
  expectNoTokenInUrl,
  expectSessionCookies,
  readSignInLink,
  server,
  tabTo,
  test,
  uniqueEmail,
} from './support/fixtures'

// The documentation client's authorization-code flow (design Decision 18's "documentation-client
// PKCE flow", settled for Slice 7 in Decision 19): the browser acts as the manifest client
// `11111111-…` on its manifest redirect URI, which `migrate` resolves against this server's
// `Identity:Issuer`. Nothing is seeded. The redirect target is answered locally, standing in
// for the documentation page, and the code is redeemed with PKCE and refreshed once.
const accounts = () => server('accounts')

const documentationClientId = '11111111-1111-1111-1111-111111111111'
const redirectPath = '/api/docs/oauth2-redirect'
const continuePath = '/openid/authorize/continue'
const continuationCookie = 'grimoire_authorize_continuation'

/** Every checked state: no serious accessibility finding and no sideways scrolling. */
async function expectCleanState(page: Page): Promise<void> {
  await expectAxeClean(page)
  await expectNoHorizontalOverflow(page)
}

async function cookieNames(context: BrowserContext): Promise<string[]> {
  return (await context.cookies()).map((cookie) => cookie.name).sort()
}

/** Nothing secret in Web Storage, IndexedDB, the history entry, or the address on a Grimoire page. */
async function expectNoSecretsOnPage(page: Page, secrets: readonly string[]): Promise<void> {
  expectNoTokenInUrl(page.url())
  const state = await page.evaluate(() => JSON.stringify(window.history.state))
  const storage = await page.evaluate(async () => ({
    localStorage: Object.keys(window.localStorage),
    sessionStorage: Object.keys(window.sessionStorage),
    indexedDb: (await window.indexedDB.databases()).map((database) => database.name ?? ''),
  }))
  expect(storage).toEqual({ localStorage: [], sessionStorage: [], indexedDb: [] })
  for (const secret of secrets) {
    expect(page.url()).not.toContain(secret)
    expect(state).not.toContain(secret)
  }
}

interface TokenResponse {
  access_token?: string
  id_token?: string
  refresh_token?: string
  token_type?: string
  expires_in?: number
  scope?: string
}

test.describe('documentation client', () => {
  test('signs in by keyboard on its manifest redirect, redeems the code with PKCE, and refreshes once', async ({
    page,
    request,
  }) => {
    const origin = new URL(accounts()).origin
    const redirectUri = `${origin}${redirectPath}`
    const verifier = randomBytes(32).toString('base64url')
    const state = randomBytes(12).toString('base64url')
    const nonce = randomBytes(12).toString('base64url')
    const authorize = new URL('/openid/authorize', origin)
    authorize.search = new URLSearchParams({
      client_id: documentationClientId,
      redirect_uri: redirectUri,
      response_type: 'code',
      scope: 'openid profile email cards:read catalog:read',
      state,
      nonce,
      code_challenge: createHash('sha256').update(verifier).digest('base64url'),
      code_challenge_method: 'S256',
    }).toString()

    // The documentation page itself is not under test: its redirect target is answered locally.
    await page.route((url) => url.pathname === redirectPath, (route) =>
      route.fulfill({
        status: 200,
        contentType: 'text/html',
        body: '<!doctype html><html lang="en"><title>API documentation</title><main><h1>Signed in</h1></main></html>',
      }),
    )

    // Anonymous: the request is kept in the continuation cookie, and that is the only cookie.
    await page.goto(authorize.href)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Continue Authorization')
    const logIn = new URL(page.url())
    expect(logIn.pathname).toBe('/users/log-in')
    expect([...logIn.searchParams]).toEqual([['continue', 'authorize']])
    const kept = await page.context().cookies()
    expect(kept.map((cookie) => cookie.name)).toEqual([continuationCookie])
    expect(kept[0]).toMatchObject({ path: continuePath, httpOnly: true, sameSite: 'Lax', secure: false })
    await expectNoSecretsOnPage(page, [verifier, state, nonce])
    await expectCleanState(page)

    // Keyboard only, with visible focus on every stop.
    const email = uniqueEmail('documentation-client')
    await tabTo(page, page.getByLabel('Email'))
    await page.keyboard.type(email)
    await tabTo(page, page.getByRole('button', { name: 'Email Me A Sign-In Link' }))
    await page.keyboard.press('Enter')
    const checkEmail = page.getByRole('heading', { level: 1 })
    await expect(checkEmail).toHaveText('Check Your Email')
    await expect(checkEmail).toBeFocused()
    // The return path is the bare resume path, never the request with its parameters.
    expect(new URL(page.url()).searchParams.get('returnUrl')).toBe(continuePath)
    expect(await cookieNames(page.context())).toEqual(['grimoire_antiforgery', continuationCookie])
    await expectNoSecretsOnPage(page, [verifier, state, nonce])
    await expectCleanState(page)

    await page.goto(await readSignInLink(accounts(), email))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Confirm Sign-In')
    await expectNoSecretsOnPage(page, [verifier, state, nonce])
    await expectCleanState(page)
    const once = page.getByRole('button', { name: 'Sign in only this time' })
    await tabTo(page, once)
    const resumed = page.waitForRequest((sent) => new URL(sent.url()).pathname === continuePath)
    await page.keyboard.press('Enter')
    expect((await resumed).isNavigationRequest()).toBe(true)
    await page.waitForURL((url) => url.pathname === redirectPath)

    // Back at the manifest redirect URI with a code and the client's own state, and no error.
    const callback = new URL(page.url())
    expect(callback.origin + callback.pathname).toBe(redirectUri)
    expect(callback.searchParams.get('state')).toBe(state)
    expect(callback.searchParams.get('error')).toBeNull()
    const code = callback.searchParams.get('code') ?? ''
    expect(code).not.toBe('')
    // The continuation was used and cleared: exactly the signed-in cookie set remains.
    await expectSessionCookies(page.context(), accounts(), 'signed-in')

    // The code redeems once, with the verifier, for the documentation client.
    const redeemed = await request.post(new URL('/oauth/token', origin).href, {
      form: {
        grant_type: 'authorization_code',
        client_id: documentationClientId,
        code,
        redirect_uri: redirectUri,
        code_verifier: verifier,
      },
    })
    expect(redeemed.status()).toBe(200)
    expect(redeemed.headers()['cache-control']).toContain('no-store')
    const tokens = (await redeemed.json()) as TokenResponse
    expect(tokens.token_type).toBe('Bearer')
    expect(tokens.access_token ?? '').not.toBe('')
    expect(tokens.id_token ?? '').not.toBe('')
    expect(tokens.refresh_token ?? '').not.toBe('')
    expect(tokens.scope?.split(' ') ?? []).not.toContain('offline_access')

    // One refresh rotates both tokens.
    const refreshed = await request.post(new URL('/oauth/token', origin).href, {
      form: {
        grant_type: 'refresh_token',
        client_id: documentationClientId,
        refresh_token: tokens.refresh_token ?? '',
      },
    })
    expect(refreshed.status()).toBe(200)
    const rotated = (await refreshed.json()) as TokenResponse
    expect(rotated.access_token ?? '').not.toBe('')
    expect(rotated.access_token).not.toBe(tokens.access_token)
    expect(rotated.refresh_token ?? '').not.toBe('')
    expect(rotated.refresh_token).not.toBe(tokens.refresh_token)

    // The same code a second time is refused, and the replay revokes what the code issued, so
    // the rotated refresh token stops working too.
    const reused = await request.post(new URL('/oauth/token', origin).href, {
      form: {
        grant_type: 'authorization_code',
        client_id: documentationClientId,
        code,
        redirect_uri: redirectUri,
        code_verifier: verifier,
      },
    })
    expect(reused.status()).toBe(400)
    expect(((await reused.json()) as { error?: string }).error).toBe('invalid_grant')

    const revoked = await request.post(new URL('/oauth/token', origin).href, {
      form: {
        grant_type: 'refresh_token',
        client_id: documentationClientId,
        refresh_token: rotated.refresh_token ?? '',
      },
    })
    expect(revoked.status()).toBe(400)
    expect(((await revoked.json()) as { error?: string }).error).toBe('invalid_grant')

    // Back in Grimoire, the browser holds no token of any kind and only its session cookies.
    await page.goto(new URL('/', origin).href)
    await expect(page.getByRole('button', { name: 'Sign Out' })).toBeVisible()
    await expectNoClientSecrets(page, 'signed-in')
    await expectNoSecretsOnPage(page, [
      verifier,
      code,
      tokens.access_token ?? '',
      tokens.refresh_token ?? '',
      rotated.access_token ?? '',
      rotated.refresh_token ?? '',
    ])
  })
})
