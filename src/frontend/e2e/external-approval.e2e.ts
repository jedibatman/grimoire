import { randomUUID } from 'node:crypto'

import type { BrowserContext, Page } from '@playwright/test'

import {
  expect,
  expectAxeClean,
  expectNoClientSecrets,
  expectNoHorizontalOverflow,
  expectNoTokenInUrl,
  expectSessionCookies,
  server,
  tabTo,
  test,
  uniqueEmail,
} from './support/fixtures'
import { loopbackProvider, seedConfirmedUser, seedExternalApproval, seedExternalIdentity } from './support/stack'

// The approval journey (design Decision 21, settled for Slice 7 in Decision 19): no upstream
// issuer runs in e2e, so the approval link an external sign-in would have mailed is seeded with
// the application's own token constants, for a seeded confirmed account, against the `providers`
// server, which configures `loopback` with an authority where nothing listens. The preview, the
// consumption, the session, and the settings read are all real. Task 5.5's in-process issuer
// proves the upstream redirect and callback.
const providers = () => server('providers')
const approvalPath = '/users/external-identities/confirm'
const settingsPath = '/users/settings'
const label = loopbackProvider.label
const invalidLink = 'The external identity confirmation link is invalid or expired.'
const reopenLink = 'This link is no longer available here. Reopen it from your email.'
const identityTaken =
  'That external identity cannot be linked here. It belongs to another account, or this account already links that provider.'
const loopbackIssuer = 'https://loopback.e2e.test'

/** Every checked state: no serious accessibility finding and no sideways scrolling. */
async function expectCleanState(page: Page): Promise<void> {
  await expectAxeClean(page)
  await expectNoHorizontalOverflow(page)
}

/** Cookie names this context holds, sorted. */
async function cookieNames(context: BrowserContext): Promise<string[]> {
  return (await context.cookies()).map((cookie) => cookie.name).sort()
}

/** Neither the address, the current history entry, Web Storage, IndexedDB, nor the page text holds the token. */
async function expectTokenGone(page: Page, token: string): Promise<void> {
  expectNoTokenInUrl(page.url())
  expect(page.url()).not.toContain(token)
  expect(await page.evaluate(() => JSON.stringify(window.history.state))).not.toContain(token)
  const storage = await page.evaluate(async () => ({
    localStorage: Object.keys(window.localStorage),
    sessionStorage: Object.keys(window.sessionStorage),
    indexedDb: (await window.indexedDB.databases()).map((database) => database.name ?? ''),
  }))
  expect(storage).toEqual({ localStorage: [], sessionStorage: [], indexedDb: [] })
  expect(await page.content()).not.toContain(token)
}

/** A confirmed account and an approval link for it, as the sign-in that found its email left them. */
function seedApproval(labelPrefix: string): { email: string; subject: string; token: string } {
  const email = uniqueEmail(labelPrefix)
  seedConfirmedUser('providers', email)
  const subject = `subject-${randomUUID()}`
  const token = seedExternalApproval('providers', email, {
    issuer: loopbackIssuer,
    subject,
    email,
    emailVerified: true,
    returnUrl: settingsPath,
  })
  return { email, subject, token }
}

/** Opens the approval link and waits for the real preview to name the provider. */
async function openApproval(page: Page, token: string): Promise<void> {
  const preview = page.waitForResponse(
    (response) => new URL(response.url()).pathname === '/app-api/account/external-approvals/preview',
  )
  await page.goto(new URL(`${approvalPath}/${token}`, providers()).href)
  expect((await preview).status()).toBe(200)
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Approve External Sign-In')
  expect(new URL(page.url()).pathname).toBe(approvalPath)
}

test.describe('external approval journey', () => {
  test('a seeded approval names the provider, approves by keyboard, and signs in to settings with the identity linked', async ({
    page,
  }) => {
    const { email, token } = seedApproval('approval-journey')
    // A page on this origin first, so Back has somewhere to go.
    await page.goto(new URL('/users/log-in', providers()).href)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Sign In Or Create Your Account')
    await expectNoClientSecrets(page, 'anonymous')

    await openApproval(page, token)

    // The label and the warning, before any submit.
    await expect(page.getByText(`A ${label} account asked to sign in to the Grimoire account that uses this email address.`)).toBeVisible()
    await expect(page.getByTestId('external-approval-warning')).toHaveText(
      `Approving lets that ${label} account sign in as you. Approve only if you just tried to sign in with ${label} yourself.`,
    )
    await expect(page.getByTestId('external-approval-error')).toHaveText('')
    await expectTokenGone(page, token)
    // The preview is an unsafe request: it leaves the antiforgery cookie and nothing else.
    expect(await cookieNames(page.context())).toEqual(['grimoire_antiforgery'])
    await expectSessionCookies(page.context(), providers(), 'signed-out')
    await expectCleanState(page)

    const approve = page.getByRole('button', { name: 'Approve And Sign In' })
    await tabTo(page, approve, 40)
    const consumed = page.waitForResponse(
      (response) => new URL(response.url()).pathname === '/app-api/account/external-approvals/consume',
    )
    await page.keyboard.press('Enter')
    expect((await consumed).status()).toBe(200)

    // The payload's return path, with nothing else in the address.
    await expect(page).toHaveURL((url) => url.pathname === settingsPath && url.search === '' && url.hash === '')
    // The route change moves focus to the new page's heading, and the sign-in is announced.
    await expect(page.getByRole('heading', { level: 1 })).toBeFocused()
    await expect(page.getByTestId('app-announcer')).toHaveText('The external identity was linked and you are now signed in.')
    const region = page.getByTestId('identities-region')
    await expect(region.getByRole('heading', { level: 2 })).toHaveText('Linked Identities')
    await expect(region.getByText(email, { exact: true })).toBeVisible()
    await expect(region.getByRole('button', { name: `Unlink ${label}`, exact: true })).toBeVisible()
    // One identity per provider: the linked provider is no longer offered.
    await expect(region.getByRole('button', { name: `Link ${label}`, exact: true })).toHaveCount(0)
    await expect(page.getByRole('button', { name: 'Sign Out' })).toBeVisible()
    await expectSessionCookies(page.context(), providers(), 'signed-in')
    await expectNoClientSecrets(page, 'signed-in')
    await expectTokenGone(page, token)
    await expectCleanState(page)

    // The session is the email owner's, for that account.
    const status = await page.request.get(new URL('/app-api/account/session', providers()).href)
    expect(((await status.json()) as { authenticated: boolean }).authenticated).toBe(true)

    // Back leaves for the page before the link: the tokened entry was replaced, not kept behind it.
    await page.goBack()
    await expect(page).toHaveURL((url) => url.pathname === '/users/log-in')
    await expectTokenGone(page, token)
    // Forward returns to settings, never to the confirm page.
    await page.goForward()
    await expect(page).toHaveURL((url) => url.pathname === settingsPath && url.search === '')
    await expect(region.getByText(email, { exact: true })).toBeVisible()
    await expectTokenGone(page, token)
  })

  test('the used link, opened again while signed in, gets the uniform invalid-link alert and changes nothing', async ({ page }) => {
    const { email, token } = seedApproval('approval-reopen')
    await openApproval(page, token)
    await page.getByRole('button', { name: 'Approve And Sign In' }).click()
    await expect(page).toHaveURL((url) => url.pathname === settingsPath)
    await expectSessionCookies(page.context(), providers(), 'signed-in')
    const session = (await page.context().cookies()).find((cookie) => cookie.name === 'grimoire_session')?.value

    const preview = page.waitForResponse(
      (response) => new URL(response.url()).pathname === '/app-api/account/external-approvals/preview',
    )
    await page.goto(new URL(`${approvalPath}/${token}`, providers()).href)
    expect((await preview).status()).toBe(400)

    await expect(page.getByTestId('external-approval-error')).toHaveText(invalidLink)
    await expect(page.getByRole('button', { name: 'Approve And Sign In' })).toHaveCount(0)
    await expect(page.getByRole('link', { name: 'Go To Sign In' })).toBeVisible()
    await expectTokenGone(page, token)
    // Still signed in on the same session: a refused preview signs nothing in or out.
    await expectSessionCookies(page.context(), providers(), 'signed-in')
    expect((await page.context().cookies()).find((cookie) => cookie.name === 'grimoire_session')?.value).toBe(session)
    await expectCleanState(page)

    // The identity is still the one linked identity.
    await page.goto(new URL(settingsPath, providers()).href)
    const region = page.getByTestId('identities-region')
    await expect(region.getByText(email, { exact: true })).toBeVisible()
    await expect(region.getByRole('button', { name: /^Unlink /u })).toHaveCount(1)
  })

  test('a link approved in another browser is refused here on submit, with a focused alert and no session', async ({
    browser,
    page,
  }) => {
    const { token } = seedApproval('approval-replay')
    // This page previews first, so its Approve button is live when the other browser approves.
    await openApproval(page, token)
    const approve = page.getByRole('button', { name: 'Approve And Sign In' })
    await expect(approve).toBeVisible()

    const other = await browser.newContext()
    try {
      const elsewhere = await other.newPage()
      await openApproval(elsewhere, token)
      await elsewhere.getByRole('button', { name: 'Approve And Sign In' }).click()
      await expect(elsewhere).toHaveURL((url) => url.pathname === settingsPath)
      await expectSessionCookies(other, providers(), 'signed-in')
    } finally {
      await other.close()
    }

    await approve.focus()
    const replayed = page.waitForResponse(
      (response) => new URL(response.url()).pathname === '/app-api/account/external-approvals/consume',
    )
    await page.keyboard.press('Enter')
    expect((await replayed).status()).toBe(400)

    const alert = page.getByTestId('external-approval-error')
    await expect(alert).toHaveText(invalidLink)
    await expect(alert).toHaveAttribute('role', 'alert')
    await expect(alert).toBeFocused()
    await expect(approve).toHaveCount(0)
    await expect(page.getByRole('link', { name: 'Go To Sign In' })).toBeVisible()
    expect(await cookieNames(page.context())).toEqual(['grimoire_antiforgery'])
    await expectSessionCookies(page.context(), providers(), 'signed-out')
    await expectTokenGone(page, token)
    await expectCleanState(page)

    // A refresh finds the holder empty.
    await page.reload()
    await expect(page.getByRole('alert')).toHaveText(reopenLink)
    await expectTokenGone(page, token)
    await expectCleanState(page)
  })
})

test.describe('external approval refused by the server', () => {
  test('an identity another account already links is refused with a 409, a focused alert, no session, and nothing consumed', async ({
    page,
  }) => {
    // The owner already links the loopback identity; a second account holds an approval for it.
    const owner = uniqueEmail('approval-owner')
    seedConfirmedUser('providers', owner)
    const subject = `subject-${randomUUID()}`
    seedExternalIdentity('providers', owner, {
      id: randomUUID(),
      provider: loopbackProvider.slug,
      issuer: loopbackIssuer,
      subject,
      email: owner,
    })
    const email = uniqueEmail('approval-taken')
    seedConfirmedUser('providers', email)
    const token = seedExternalApproval('providers', email, {
      issuer: loopbackIssuer,
      subject,
      email,
      emailVerified: true,
      returnUrl: settingsPath,
    })

    await openApproval(page, token)
    const approve = page.getByRole('button', { name: 'Approve And Sign In' })
    await expect(approve).toBeVisible()
    await expectCleanState(page)

    await tabTo(page, approve, 40)
    const consumed = page.waitForResponse(
      (response) => new URL(response.url()).pathname === '/app-api/account/external-approvals/consume',
    )
    await page.keyboard.press('Enter')
    const refused = await consumed
    expect(refused.status()).toBe(409)
    expect(((await refused.json()) as { type?: string }).type).toBe('urn:grimoire:problem:external-identity-unavailable')

    const alert = page.getByTestId('external-approval-error')
    await expect(alert).toHaveText(identityTaken)
    await expect(alert).toHaveAttribute('role', 'alert')
    await expect(alert).toBeFocused()
    await expect(approve).toHaveCount(0)
    await expect(page.getByRole('link', { name: 'Go To Sign In' })).toBeVisible()
    expect(await cookieNames(page.context())).toEqual(['grimoire_antiforgery'])
    await expectSessionCookies(page.context(), providers(), 'signed-out')
    await expectTokenGone(page, token)
    await expectCleanState(page)

    // Nothing was consumed: the same link still previews.
    await openApproval(page, token)
    await expect(page.getByRole('button', { name: 'Approve And Sign In' })).toBeVisible()
  })
})

test.describe('the loopback provider on unified access', () => {
  test('is offered from real session status, and choosing it by keyboard lands on the fixed unavailable page', async ({
    page,
  }) => {
    await page.goto(new URL('/users/log-in', providers()).href)

    const choices = page.getByTestId('provider-choices')
    const start = choices.getByRole('button', { name: `Continue With ${label}` })
    await expect(start).toBeVisible()
    await expect(start.locator('xpath=ancestor::form')).toHaveAttribute('action', `/auth/${loopbackProvider.slug}`)
    await expect(start.locator('xpath=ancestor::form')).toHaveAttribute('method', 'post')
    await expectNoClientSecrets(page, 'anonymous')
    await expectCleanState(page)

    await tabTo(page, start, 40)
    const post = page.waitForRequest(
      (request) => request.method() === 'POST' && new URL(request.url()).pathname === `/auth/${loopbackProvider.slug}`,
    )
    await page.keyboard.press('Enter')

    // Discovery is refused at the loopback authority, so the start redirects to the fixed page
    // with no upstream redirect and no correlation or nonce state.
    const sent = await post
    expect(new URLSearchParams(sent.postData() ?? '').get('__RequestVerificationToken')).toBeTruthy()
    const refused = await sent.response()
    expect(refused?.status()).toBe(303)
    expect(refused?.headers()['location']).toBe('/users/log-in?reason=external-unavailable')

    await expect(page).toHaveURL((url) => url.pathname === '/users/log-in' && url.search === '')
    const outcome = page.getByTestId('sign-in-outcome')
    await expect(outcome).toHaveText('That sign-in provider is unavailable right now. Try again in a moment.')
    await expect(outcome).toHaveAttribute('role', 'alert')
    await expect(outcome).toBeFocused()
    // Only the antiforgery cookie the start fetched: no correlation, nonce, external, or session cookie.
    expect(await cookieNames(page.context())).toEqual(['grimoire_antiforgery'])
    await expectSessionCookies(page.context(), providers(), 'signed-out')
    expectNoTokenInUrl(page.url())
    await expectCleanState(page)

    // The email form still works beside the refused provider.
    await page.getByLabel('Email', { exact: true }).fill(uniqueEmail('providers-email'))
    await page.getByRole('button', { name: 'Email Me A Sign-In Link' }).click()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Check Your Email')
  })
})
