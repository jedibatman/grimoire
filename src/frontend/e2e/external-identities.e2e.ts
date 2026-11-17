import { randomBytes, randomUUID } from 'node:crypto'

import type { APIRequestContext, Page } from '@playwright/test'

import {
  expect,
  expectAxeClean,
  expectNoClientSecrets,
  expectNoHorizontalOverflow,
  expectNoTokenInUrl,
  expectSessionCookies,
  realProblem,
  server,
  signIn,
  tabTo,
  test,
  uniqueEmail,
} from './support/fixtures'
import { ageAuthentication, seedExternalIdentity } from './support/stack'

// External sign-in, linking, and approval states the release stack can reach without a reachable
// upstream issuer. No provider is configured on the `accounts` server (the default), so states
// that need one replace session status or the settings read with the real response plus
// providers or identities. The full approval journey, with a seeded approval token, and a real
// start against a loopback-authority provider live in `external-approval.e2e.ts`, on the
// `providers` server.
const accounts = () => server('accounts')
const settingsPath = '/users/settings'
const approvalPath = '/users/external-identities/confirm'

const github = { slug: 'github', label: 'GitHub' }
const gitlab = { slug: 'gitlab', label: 'GitLab' }
const identityId = '5b6c7d8e-9f0a-4b1c-8d2e-3f4a5b6c7d8e'

/** Every checked state: no serious accessibility finding and no sideways scrolling. */
async function expectCleanState(page: Page): Promise<void> {
  await expectAxeClean(page)
  await expectNoHorizontalOverflow(page)
}

/** A token-shaped value no server ever issued. */
function unknownToken(): string {
  return randomBytes(32).toString('base64url')
}

/** Session status as the server sends it, plus `providers`, as if they were configured. */
async function withProviders(page: Page, providers: ReadonlyArray<{ slug: string; label: string }>): Promise<void> {
  await page.route('**/app-api/account/session', async (route) => {
    if (route.request().method() !== 'GET') {
      return route.fallback()
    }
    const response = await route.fetch()
    const body = (await response.json()) as Record<string, unknown>
    return route.fulfill({ response, json: { ...body, providers } })
  })
}

/** The settings read as the server sends it, plus linked identities and linkable providers. */
async function withIdentities(
  page: Page,
  identities: ReadonlyArray<{ id: string; provider: string; label: string; email: string | null }>,
  linkableProviders: ReadonlyArray<{ slug: string; label: string }>,
): Promise<void> {
  await page.route('**/app-api/account/settings', async (route) => {
    const response = await route.fetch()
    const body = (await response.json()) as Record<string, unknown>
    return route.fulfill({ response, json: { ...body, identities, linkableProviders } })
  })
}

/** A problem body this server really sends, retyped. */
async function retypedProblem(
  request: APIRequestContext,
  status: number,
  type: string,
  title: string,
): Promise<string> {
  const unauthenticated = await realProblem(request, new URL('/app-api/account/settings', accounts()).href, 401)
  return JSON.stringify({ ...unauthenticated, status, title, type })
}

/** Signs in fresh and lands on settings. */
async function openSettings(page: Page, email: string): Promise<void> {
  await signIn(page, accounts(), { email, returnUrl: settingsPath })
  await expect(page).toHaveURL(new RegExp(`${settingsPath}$`, 'u'))
  await expect(page.getByTestId('identities-region')).toBeVisible()
}

/** The approval page left no token anywhere a script or a later visit could find it. */
async function expectApprovalTokenGone(page: Page, token: string): Promise<void> {
  expect(new URL(page.url()).pathname).toBe(approvalPath)
  expectNoTokenInUrl(page.url())
  expect(await page.evaluate(() => JSON.stringify(window.history.state))).not.toContain(token)
  const storage = await page.evaluate(async () => ({
    localStorage: Object.keys(window.localStorage),
    sessionStorage: Object.keys(window.sessionStorage),
    indexedDb: (await window.indexedDB.databases()).map((database) => database.name ?? ''),
  }))
  expect(storage).toEqual({ localStorage: [], sessionStorage: [], indexedDb: [] })
}

test.describe('provider choices on unified access', () => {
  test('none are offered when no provider is configured, the default', async ({ page }) => {
    await page.goto(new URL('/users/log-in', accounts()).href)

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Sign In Or Create Your Account')
    await expect(page.getByLabel('Email')).toBeVisible()
    await expect(page.getByTestId('provider-choices')).toHaveCount(0)
    await expect(page.getByRole('button', { name: /^Continue With/u })).toHaveCount(0)
    await expectNoClientSecrets(page, 'anonymous')
    await expectCleanState(page)
  })

  test('configured providers are form posts, and listing them sets no cookie', async ({ page }) => {
    await withProviders(page, [github, gitlab])

    await page.goto(new URL('/users/log-in?returnUrl=%2Fcatalog', accounts()).href)

    const choices = page.getByTestId('provider-choices')
    await expect(choices.getByRole('heading', { level: 2 })).toHaveText('Or Use Another Provider')
    const start = choices.getByRole('button', { name: 'Continue With GitHub' })
    await expect(start).toBeVisible()
    await expect(choices.getByRole('button', { name: 'Continue With GitLab' })).toBeVisible()
    await expect(start.locator('xpath=ancestor::form')).toHaveAttribute('action', '/auth/github')
    await expect(start.locator('xpath=ancestor::form')).toHaveAttribute('method', 'post')
    // The antiforgery token is fetched only when a start is chosen.
    await expect(choices.locator('input')).toHaveCount(0)
    await expectNoClientSecrets(page, 'anonymous')
    await expectCleanState(page)
  })

  test('reauthentication hides provider choices beside the read-only email', async ({ page }) => {
    const email = uniqueEmail('external-reauth')
    await signIn(page, accounts(), { email })
    ageAuthentication('accounts', email, 11)
    await withProviders(page, [github])

    await page.goto(new URL(settingsPath, accounts()).href)

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Confirm It Is You')
    const field = page.getByLabel('Email', { exact: true })
    await expect(field).toHaveValue(email)
    await expect(field).toHaveAttribute('readonly', '')
    await expect(page.getByTestId('provider-choices')).toHaveCount(0)
    await expect(page.getByRole('button', { name: 'Continue With GitHub' })).toHaveCount(0)
    await expectNoClientSecrets(page, 'signed-in')
    await expectCleanState(page)
  })

  // The e2e servers all run with the identity gate open, so a closed gate's session status is
  // played back from a real problem body; an aborted read stands for an unreachable server.
  for (const failure of ['identity-unavailable', 'network'] as const) {
    test(`no choices appear while session status fails (${failure}), and the email form still works`, async ({ page, request }) => {
      const body =
        failure === 'identity-unavailable'
          ? await retypedProblem(request, 503, 'urn:grimoire:problem:identity-unavailable', 'Identity is unavailable.')
          : null
      await page.route('**/app-api/account/session', (route) => {
        if (route.request().method() !== 'GET') {
          return route.fallback()
        }
        return body === null
          ? route.abort('connectionrefused')
          : route.fulfill({ status: 503, contentType: 'application/problem+json', body })
      })

      await page.goto(new URL('/users/log-in', accounts()).href)

      const field = page.getByLabel('Email', { exact: true })
      await expect(field).toBeVisible()
      await expect(page.getByTestId('provider-choices')).toHaveCount(0)
      await expect(page.getByRole('button', { name: /^Continue With/u })).toHaveCount(0)
      await expectCleanState(page)

      await field.fill(uniqueEmail(`external-status-${failure}`))
      await page.getByRole('button', { name: 'Email Me A Sign-In Link' }).click()

      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Check Your Email')
      await expect(page.getByTestId('provider-choices')).toHaveCount(0)
      await expectCleanState(page)
    })
  }
})

test.describe('identities region', () => {
  test('is empty when nothing is linked and no provider is configured, the default', async ({ page }) => {
    await openSettings(page, uniqueEmail('identities-empty'))

    const region = page.getByTestId('identities-region')
    await expect(region.getByRole('heading', { level: 2 })).toHaveText('Linked Identities')
    await expect(region.getByText('No external identities are linked yet.')).toBeVisible()
    await expect(region.getByText('No external sign-in providers are configured.')).toBeVisible()
    await expect(region.getByRole('button')).toHaveCount(0)
    await expect(page.getByTestId('identities-status')).toHaveText('')
    await expect(page.getByTestId('identities-error')).toHaveText('')
    await expectNoClientSecrets(page, 'signed-in')
    await expectCleanState(page)
  })

  test('lists linked identities and linkable providers, and unlink recovers focus to the heading', async ({ page }) => {
    await withProviders(page, [github, gitlab])
    await withIdentities(page, [{ id: identityId, provider: 'github', label: 'GitHub', email: 'octo@example.test' }], [gitlab])
    await page.route(`**/app-api/account/external-identities/${identityId}`, (route) =>
      route.request().method() === 'DELETE' ? route.fulfill({ status: 204 }) : route.fallback(),
    )
    await openSettings(page, uniqueEmail('identities-listed'))

    const region = page.getByTestId('identities-region')
    await expect(region.getByText('octo@example.test')).toBeVisible()
    await expect(region.getByRole('heading', { level: 3 })).toHaveText('Available Providers')
    const linkGitLab = region.getByRole('button', { name: 'Link GitLab' })
    await expect(linkGitLab.locator('xpath=ancestor::form')).toHaveAttribute('action', '/auth/gitlab/link')
    await expectCleanState(page)

    page.once('dialog', (dialog) => void dialog.accept())
    await region.getByRole('button', { name: 'Unlink GitHub' }).click()

    await expect(page.getByTestId('identities-status')).toHaveText('The external identity was unlinked.')
    await expect(region.getByRole('heading', { level: 2, name: 'Linked Identities' })).toBeFocused()
    await expect(region.getByText('No external identities are linked yet.')).toBeVisible()
    await expect(region.getByRole('button', { name: 'Link GitHub' })).toBeVisible()
    await expectCleanState(page)
  })

  test('keeps the last sign-in method with an alert, and focus stays on the button', async ({ page, request }) => {
    const body = await retypedProblem(
      request,
      409,
      'urn:grimoire:problem:last-sign-in-method',
      'The last sign-in method cannot be unlinked.',
    )
    await withProviders(page, [github])
    await withIdentities(page, [{ id: identityId, provider: 'github', label: 'GitHub', email: null }], [])
    await page.route(`**/app-api/account/external-identities/${identityId}`, (route) =>
      route.fulfill({ status: 409, contentType: 'application/problem+json', body }),
    )
    await openSettings(page, uniqueEmail('identities-last'))
    const unlink = page.getByRole('button', { name: 'Unlink GitHub' })

    page.once('dialog', (dialog) => void dialog.accept())
    await unlink.click()

    await expect(page.getByTestId('identities-error')).toHaveText(
      'You must keep at least one sign-in method linked to your account.',
    )
    await expect(unlink).toBeFocused()
    await expect(page.getByText('No email shared by this provider')).toBeVisible()
    await expectCleanState(page)
  })

  for (const [label, status, type, headers, message] of [
    ['rate-limited', 429, 'urn:grimoire:problem:rate-limited', { 'Retry-After': '30' }, 'Too many requests. Try again in 30 seconds.'],
    [
      'identity-unavailable',
      503,
      'urn:grimoire:problem:identity-unavailable',
      {},
      'Linked identities are unavailable right now. Nothing was changed. Try again in a moment.',
    ],
  ] as const) {
    test(`a ${label} unlink keeps the identity, with an alert, and focus stays on the button`, async ({ page, request }) => {
      const body = await retypedProblem(request, status, type, 'Problem')
      await withIdentities(page, [{ id: identityId, provider: 'github', label: 'GitHub', email: 'octo@example.test' }], [])
      await page.route(`**/app-api/account/external-identities/${identityId}`, (route) =>
        route.fulfill({ status, headers, contentType: 'application/problem+json', body }),
      )
      await openSettings(page, uniqueEmail(`identities-${label}`))
      const unlink = page.getByRole('button', { name: 'Unlink GitHub' })

      page.once('dialog', (dialog) => void dialog.accept())
      await unlink.click()

      await expect(page.getByTestId('identities-error')).toHaveText(message)
      await expect(page.getByTestId('identities-status')).toHaveText('')
      await expect(unlink).toBeFocused()
      await expect(unlink).not.toHaveAttribute('aria-disabled', 'true')
      await expect(page.getByText('octo@example.test')).toBeVisible()
      await expectCleanState(page)
    })
  }

  test('a real unlink, by keyboard, sends antiforgery and the expected user, and the row is gone', async ({ page }) => {
    const email = uniqueEmail('identities-real-unlink')
    await signIn(page, accounts(), { email, returnUrl: settingsPath })
    const id = randomUUID()
    seedExternalIdentity('accounts', email, {
      id,
      provider: 'e2e-provider',
      issuer: 'https://issuer.e2e.test',
      // A quote and backslashes exercise the psql variable quoting; the email shows them back intact.
      subject: `subject-${id}-o'neil\\path`,
      email: "o'neil\\\\x@example.test",
    })
    const status = await page.request.get(new URL('/app-api/account/session', accounts()).href)
    const { userId } = (await status.json()) as { userId: string }

    await page.reload()
    const region = page.getByTestId('identities-region')
    await expect(region.getByText("o'neil\\\\x@example.test", { exact: true })).toBeVisible()
    const unlink = region.getByRole('button', { name: 'Unlink e2e-provider' })
    await expectCleanState(page)

    await tabTo(page, unlink, 40)
    const sent = page.waitForRequest(
      (request) =>
        request.method() === 'DELETE' && new URL(request.url()).pathname === `/app-api/account/external-identities/${id}`,
    )
    page.once('dialog', (dialog) => void dialog.accept())
    await page.keyboard.press('Enter')

    const deletion = await sent
    const headers = await deletion.allHeaders()
    expect(headers['x-xsrf-token']).toBeTruthy()
    expect(headers['x-grimoire-expected-user']).toBe(userId)
    expect((await deletion.response())?.status()).toBe(204)
    await expect(page.getByTestId('identities-status')).toHaveText('The external identity was unlinked.')
    await expect(region.getByRole('heading', { level: 2, name: 'Linked Identities' })).toBeFocused()
    await expect(region.getByText('No external identities are linked yet.')).toBeVisible()
    await expectCleanState(page)

    // The row is really gone: a fresh read lists nothing.
    await page.reload()
    await expect(region.getByText('No external identities are linked yet.')).toBeVisible()
    await expect(region.getByRole('button', { name: 'Unlink e2e-provider' })).toHaveCount(0)
  })

  test('a real unlink refused for recency goes to reauthentication, saying nothing was saved', async ({ page }) => {
    const email = uniqueEmail('identities-unlink-stale')
    await signIn(page, accounts(), { email, returnUrl: settingsPath })
    const id = randomUUID()
    seedExternalIdentity('accounts', email, {
      id,
      provider: 'e2e-provider',
      issuer: 'https://issuer.e2e.test',
      subject: `subject-${id}`,
      email: null,
    })
    await page.reload()
    const unlink = page.getByRole('button', { name: 'Unlink e2e-provider' })
    await expect(unlink).toBeVisible()
    // The ten-minute window closes while the page is open.
    ageAuthentication('accounts', email, 11)

    const sent = page.waitForResponse(
      (response) =>
        response.request().method() === 'DELETE' &&
        new URL(response.url()).pathname === `/app-api/account/external-identities/${id}`,
    )
    page.once('dialog', (dialog) => void dialog.accept())
    await unlink.click()

    expect((await sent).status()).toBe(403)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Confirm It Is You')
    const target = new URL(page.url())
    expect(target.pathname).toBe('/users/log-in')
    expect(target.searchParams.get('reason')).toBe('reauthentication-required-unsaved')
    expect(target.searchParams.get('returnUrl')).toBe(settingsPath)
    await expectSessionCookies(page.context(), accounts(), 'signed-in')
    await expectCleanState(page)
  })
})

test.describe('external approval confirmation', () => {
  test('an empty holder asks to reopen the link, with no submit', async ({ page }) => {
    await page.goto(new URL(approvalPath, accounts()).href)

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Approve External Sign-In')
    await expect(page.getByRole('alert')).toHaveText('This link is no longer available here. Reopen it from your email.')
    await expect(page.getByRole('button', { name: 'Approve And Sign In' })).toHaveCount(0)
    await expect(page.getByRole('link', { name: 'Go To Sign In' })).toBeVisible()
    await expectNoClientSecrets(page, 'anonymous')
    await expectCleanState(page)
  })

  test('an unknown token gets the uniform invalid-link alert from the real preview', async ({ page }) => {
    const token = unknownToken()
    await page.goto(new URL('/users/log-in', accounts()).href)
    await expect(page.getByLabel('Email')).toBeVisible()

    await page.goto(new URL(`${approvalPath}/${token}`, accounts()).href)

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Approve External Sign-In')
    await expect(page.getByTestId('external-approval-error')).toHaveText(
      'The external identity confirmation link is invalid or expired.',
    )
    await expect(page.getByRole('button', { name: 'Approve And Sign In' })).toHaveCount(0)
    await expect(page.getByRole('link', { name: 'Go To Sign In' })).toBeVisible()
    await expectApprovalTokenGone(page, token)
    // The preview is an unsafe request: it may leave the antiforgery cookie, never a session.
    await expectSessionCookies(page.context(), accounts(), 'signed-out')
    await expectCleanState(page)

    // A refresh finds the holder empty.
    await page.reload()
    await expect(page.getByRole('alert')).toHaveText('This link is no longer available here. Reopen it from your email.')

    // Back leaves for the page before the link: the tokened entry was replaced, not kept behind it.
    await page.goBack()
    await expect(page).toHaveURL(/\/users\/log-in$/u)
    await expect(page.getByLabel('Email')).toBeVisible()
    // Forward returns to the confirm page without the token, so the holder is empty again.
    await page.goForward()
    await expect(page).toHaveURL(new RegExp(`${approvalPath}$`, 'u'))
    await expect(page.getByRole('alert')).toHaveText('This link is no longer available here. Reopen it from your email.')
    expectNoTokenInUrl(page.url())
  })

  test('the preview names the provider and warns before submit; a refused approval is focused', async ({ page, request }) => {
    const invalid = await retypedProblem(request, 400, 'urn:grimoire:problem:invalid-link', 'The link is invalid.')
    await page.route('**/app-api/account/external-approvals/preview', (route) =>
      route.fulfill({ status: 200, json: { label: 'GitHub' } }),
    )
    await page.route('**/app-api/account/external-approvals/consume', (route) =>
      route.fulfill({ status: 400, contentType: 'application/problem+json', body: invalid }),
    )
    const token = unknownToken()

    await page.goto(new URL(`${approvalPath}/${token}`, accounts()).href)

    await expect(page.getByTestId('external-approval-warning')).toHaveText(
      'Approving lets that GitHub account sign in as you. Approve only if you just tried to sign in with GitHub yourself.',
    )
    const approve = page.getByRole('button', { name: 'Approve And Sign In' })
    await expect(approve).toBeVisible()
    await expectApprovalTokenGone(page, token)
    await expectCleanState(page)

    await approve.click()

    const alert = page.getByTestId('external-approval-error')
    await expect(alert).toHaveText('The external identity confirmation link is invalid or expired.')
    await expect(alert).toBeFocused()
    await expect(approve).toHaveCount(0)
    await expectSessionCookies(page.context(), accounts(), 'signed-out')
    await expectCleanState(page)
  })

  for (const [label, status, type, message] of [
    ['rate-limited', 429, 'urn:grimoire:problem:rate-limited', 'Too many attempts. Wait a minute, then try again.'],
    ['identity-unavailable', 503, 'urn:grimoire:problem:identity-unavailable', 'Approval is unavailable right now. Try again in a moment.'],
  ] as const) {
    test(`a ${label} preview offers Try Again, which restores the page with focus on its heading`, async ({ page, request }) => {
      const body = await retypedProblem(request, status, type, 'Problem')
      let refuse = true
      await page.route('**/app-api/account/external-approvals/preview', (route) =>
        refuse
          ? route.fulfill({ status, contentType: 'application/problem+json', body })
          : route.fulfill({ status: 200, json: { label: 'GitHub' } }),
      )

      await page.goto(new URL(`${approvalPath}/${unknownToken()}`, accounts()).href)

      await expect(page.getByTestId('external-approval-error')).toHaveText(message)
      const retry = page.getByRole('button', { name: 'Try Again' })
      await expect(retry).toBeVisible()
      await expectCleanState(page)

      refuse = false
      await retry.focus()
      await page.keyboard.press('Enter')

      await expect(page.getByRole('button', { name: 'Approve And Sign In' })).toBeVisible()
      await expect(page.getByTestId('external-approval-error')).toHaveText('')
      await expect(page.getByRole('heading', { level: 1 })).toBeFocused()
    })
  }
})

test.describe('external outcomes reported by the redirect back', () => {
  for (const [reason, role, message] of [
    ['external-failed', 'alert', 'The external identity could not be used to sign in.'],
    ['external-rate-limited', 'alert', 'Too many sign-in attempts. Wait a minute, then try again.'],
    [
      'external-approval-sent',
      'status',
      'A Grimoire account already uses that email address. Check your email to approve this sign-in.',
    ],
  ] as const) {
    test(`sign-in shows ${reason} once, focused, and drops it from the address`, async ({ page }) => {
      await page.goto(new URL(`/users/log-in?reason=${reason}`, accounts()).href)

      const outcome = page.getByTestId('sign-in-outcome')
      await expect(outcome).toHaveText(message)
      await expect(outcome).toHaveAttribute('role', role)
      await expect(outcome).toBeFocused()
      await expect(page.getByTestId('sign-in-reason')).toHaveText('')
      await expect(page.getByTestId('access-error')).toHaveText('')
      await expect(page).toHaveURL(/\/users\/log-in$/u)
      await expectNoClientSecrets(page, 'anonymous')
      await expectCleanState(page)

      await page.reload()
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Sign In Or Create Your Account')
      await expect(outcome).toHaveCount(0)
    })
  }

  for (const [reason, role, message] of [
    ['external-linked', 'status', 'The external identity was linked to your account.'],
    ['external-link-failed', 'alert', 'That identity could not be linked to your account.'],
    ['external-rate-limited', 'alert', 'Too many attempts to link a provider. Wait a minute, then try again.'],
  ] as const) {
    test(`settings shows ${reason} once, focused, and drops it from the address`, async ({ page }) => {
      await openSettings(page, uniqueEmail(`identities-${reason}`))

      await page.goto(new URL(`${settingsPath}?reason=${reason}`, accounts()).href)

      const outcome = page.getByTestId('settings-outcome')
      await expect(outcome).toHaveText(message)
      await expect(outcome).toHaveAttribute('role', role)
      await expect(outcome).toBeFocused()
      await expect(page.getByTestId('settings-notice')).toHaveText('')
      await expect(page).toHaveURL(new RegExp(`${settingsPath}$`, 'u'))
      await expect(page.getByTestId('identities-region')).toBeVisible()
      await expectNoClientSecrets(page, 'signed-in')
      await expectCleanState(page)

      await page.reload()
      await expect(page.getByTestId('identities-region')).toBeVisible()
      await expect(outcome).toHaveCount(0)
    })
  }
})

test.describe('real starts refused by the server', () => {
  // A provider slug no server configures: the real start route refuses it with a 303 to a fixed
  // page, with no upstream issuer involved. Only the provider list is replaced; the click, the
  // antiforgery fetch, the form post, and the redirect are all real.
  const unknown = { slug: 'no-such-provider', label: 'Nowhere' }

  test('an unknown sign-in provider comes back to sign-in with a focused alert and only the antiforgery cookie', async ({ page }) => {
    await withProviders(page, [unknown])
    await page.goto(new URL('/users/log-in', accounts()).href)
    const start = page.getByRole('button', { name: 'Continue With Nowhere' })
    await expect(start).toBeVisible()

    const post = page.waitForRequest((request) => request.method() === 'POST' && new URL(request.url()).pathname === '/auth/no-such-provider')
    await start.click()

    const sent = await post
    expect(new URLSearchParams(sent.postData() ?? '').get('__RequestVerificationToken')).toBeTruthy()
    expect((await sent.response())?.status()).toBe(303)
    await expect(page).toHaveURL(/\/users\/log-in$/u)
    const outcome = page.getByTestId('sign-in-outcome')
    await expect(outcome).toHaveText('The external identity could not be used to sign in.')
    await expect(outcome).toHaveAttribute('role', 'alert')
    await expect(outcome).toBeFocused()
    // The start fetched an antiforgery token, so its cookie remains; no session was made.
    expect((await page.context().cookies()).map((cookie) => cookie.name)).toEqual(['grimoire_antiforgery'])
    await expectSessionCookies(page.context(), accounts(), 'signed-out')
    expectNoTokenInUrl(page.url())
    await expectCleanState(page)
  })

  test('an unknown link provider comes back to settings with a focused alert, still signed in', async ({ page }) => {
    await withIdentities(page, [], [unknown])
    await openSettings(page, uniqueEmail('identities-link-unknown'))
    const start = page.getByRole('button', { name: 'Link Nowhere' })
    await expect(start).toBeVisible()

    const post = page.waitForRequest(
      (request) => request.method() === 'POST' && new URL(request.url()).pathname === '/auth/no-such-provider/link',
    )
    await start.click()

    const sent = await post
    const fields = new URLSearchParams(sent.postData() ?? '')
    expect(fields.get('__RequestVerificationToken')).toBeTruthy()
    expect(fields.has('returnUrl')).toBe(false)
    expect((await sent.response())?.status()).toBe(303)
    await expect(page).toHaveURL(new RegExp(`${settingsPath}$`, 'u'))
    const outcome = page.getByTestId('settings-outcome')
    await expect(outcome).toHaveText('That identity could not be linked to your account.')
    await expect(outcome).toHaveAttribute('role', 'alert')
    await expect(outcome).toBeFocused()
    await expect(page.getByTestId('identities-region')).toBeVisible()
    await expectSessionCookies(page.context(), accounts(), 'signed-in')
    await expectNoClientSecrets(page, 'signed-in')
    await expectCleanState(page)
  })
})
