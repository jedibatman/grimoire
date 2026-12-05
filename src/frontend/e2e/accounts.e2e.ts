import type { Page } from '@playwright/test'

import {
  catalogListPath,
  catalogStatus,
  expect,
  expectAxeClean,
  expectNoClientSecrets,
  expectNoHorizontalOverflow,
  expectNoTokenInUrl,
  expectSessionCookies,
  noticeStack,
  readSignInLink,
  realProblem,
  requestSignInLink,
  server,
  signIn,
  tabTo,
  test,
  uniqueEmail,
} from './support/fixtures'

// Account journeys sign in fresh on their own server, whose access-request limit is raised:
// every sign-in and sign-out replaces the session row, so no shared storage state survives them.
const accounts = () => server('accounts')

test.describe('unified access', () => {
  test('signs in from a protected page and returns there with exactly the session cookies', async ({
    page,
    request,
  }) => {
    await page.goto(new URL('/catalog/mtg/cards?q=alpha', accounts()).href)

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Sign In Or Create Your Account')
    await expect(page.getByRole('status').filter({ hasText: 'Sign in to open that page.' })).toBeVisible()
    const logIn = new URL(page.url())
    expect(logIn.pathname).toBe('/users/log-in')
    expect(logIn.searchParams.get('returnUrl')).toBe('/catalog/mtg/cards?q=alpha')
    expect(logIn.searchParams.get('reason')).toBe('sign-in-required')
    await expectNoClientSecrets(page, 'anonymous')
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)

    const email = uniqueEmail('journey')
    await page.getByLabel('Email').fill(email)
    await page.getByRole('button', { name: 'Email Me A Sign-In Link' }).click()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Check Your Email')
    expect(new URL(page.url()).searchParams.get('returnUrl')).toBe('/catalog/mtg/cards?q=alpha')
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)

    const link = await readSignInLink(accounts(), email)
    const token = new URL(link).pathname.split('/').at(-1) ?? ''
    await page.goto(link)

    // The token left the address bar and history before the router saw it.
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Confirm Sign-In')
    expect(new URL(page.url()).pathname).toBe('/users/log-in/confirm')
    expectNoTokenInUrl(page.url())
    expect(await page.evaluate(() => JSON.stringify(window.history.state))).not.toContain(token)
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)

    await page.getByRole('button', { name: 'Keep me signed in on this device' }).click()

    await expect(page).toHaveURL(/\/catalog\/mtg\/cards\?q=alpha$/u)
    await expect(noticeStack(page)).toContainText('You are signed in.')
    await expect(catalogStatus(page)).toHaveText('Showing 2 cards for “alpha” on page 1.')
    await expect(page.getByRole('button', { name: 'Sign Out' })).toBeVisible()
    await expectNoClientSecrets(page, 'signed-in')

    // API checks ride the signed-in context; the cookie-less request fixture stays anonymous.
    const signedIn = await page.request.get(new URL(catalogListPath, accounts()).href)
    expect(signedIn.status()).toBe(200)
    const anonymous = await request.get(new URL(catalogListPath, accounts()).href)
    expect(anonymous.status()).toBe(401)
  })

  test('a refreshed confirm page asks to reopen the link and Back never shows the token', async ({ page }) => {
    const email = uniqueEmail('refresh')
    await requestSignInLink(page, accounts(), email)
    const link = await readSignInLink(accounts(), email)
    await page.goto(link)
    await expect(page.getByRole('button', { name: 'Keep me signed in on this device' })).toBeVisible()

    await page.reload()
    await expect(page.getByRole('alert')).toHaveText('This link is no longer available here. Reopen it from your email.')
    await expect(page.getByRole('button', { name: 'Keep me signed in on this device' })).toHaveCount(0)
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)

    await page.goBack()
    expectNoTokenInUrl(page.url())
    await expectSessionCookies(page.context(), accounts(), 'signed-out')
  })

  test('signs out from the header, and the used link cannot sign in again', async ({ page }) => {
    const email = uniqueEmail('sign-out')
    await requestSignInLink(page, accounts(), email)
    const link = await readSignInLink(accounts(), email)
    await page.goto(link)
    await page.getByRole('button', { name: 'Sign in only this time' }).click()
    await expect(page.getByRole('button', { name: 'Sign Out' })).toBeVisible()
    await expectSessionCookies(page.context(), accounts(), 'signed-in')

    await page.getByRole('button', { name: 'Sign Out' }).click()

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Sign In Or Create Your Account')
    await expect(page.getByTestId('app-announcer')).toHaveText('You are signed out.')
    await expect(noticeStack(page)).toContainText('You are signed out.')
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)
    await expectSessionCookies(page.context(), accounts(), 'signed-out')
    expect((await page.request.get(new URL(catalogListPath, accounts()).href)).status()).toBe(401)

    await page.goto(link)
    await page.getByRole('button', { name: 'Keep me signed in on this device' }).click()
    const alert = page.getByRole('alert')
    await expect(alert).toHaveText('This link is invalid or it has expired. Request a new one.')
    await expect(alert).toBeFocused()
    await expect(page.getByRole('link', { name: 'Request A New Link' })).toBeVisible()
    await expectSessionCookies(page.context(), accounts(), 'signed-out')
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)
  })

  test('shows the server field error for an invalid address', async ({ page }) => {
    await page.goto(new URL('/users/log-in', accounts()).href)
    const field = page.getByLabel('Email')
    await field.fill('not an address')
    await page.getByRole('button', { name: 'Email Me A Sign-In Link' }).click()

    await expect(page.locator('#access-email-error')).toHaveText('must have the @ sign and no spaces')
    await expect(field).toHaveAttribute('aria-invalid', 'true')
    await expect(field).toHaveAttribute('aria-describedby', 'access-email-error')
    await expect(field).toBeFocused()
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)
  })

  test('a one-time sign-in reaches the home page by default', async ({ page }) => {
    await signIn(page, accounts(), { email: uniqueEmail('default-next'), remember: false })

    expect(new URL(page.url()).pathname).toBe('/')
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Build from the cards you own.')
    await expect(page.getByRole('link', { name: 'Open The Catalog' })).toHaveAttribute('href', '/catalog/mtg/cards')
    await expectNoClientSecrets(page, 'signed-in')
  })
})

/** The signed-in user id this page's context holds, from session status. */
async function signedInUserId(page: Page): Promise<string> {
  const response = await page.request.get(new URL('/app-api/account/session', accounts()).href)
  expect(response.status()).toBe(200)
  const body = (await response.json()) as { authenticated: boolean; userId?: string }
  expect(body.authenticated).toBe(true)
  expect(typeof body.userId).toBe('string')
  return body.userId ?? ''
}

test.describe('keyboard and recovery', () => {
  test('empty live regions are in the accessibility tree before their text arrives', async ({ page }) => {
    await page.goto(new URL('/users/log-in', accounts()).href)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Sign In Or Create Your Account')
    await expect(page.getByLabel('Email')).toBeVisible()

    // No reason and no error yet: both regions are empty, hidden visually, and still exposed, so a
    // screen reader is already watching them when text arrives.
    const status = page.getByRole('status')
    const alert = page.getByRole('alert')
    await expect(status).toHaveCount(1)
    await expect(status).toHaveText('')
    await expect(alert).toHaveCount(1)
    await expect(alert).toHaveText('')
    for (const region of [status, alert]) {
      expect(await region.evaluate((element) => getComputedStyle(element).display)).not.toBe('none')
    }
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)
  })

  test('signs in with the keyboard alone, with visible focus on every account route', async ({ page }) => {
    const email = uniqueEmail('keyboard')
    await page.goto(new URL('/users/log-in', accounts()).href)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Sign In Or Create Your Account')

    const field = page.getByLabel('Email')
    await tabTo(page, field)
    await page.keyboard.type(email)
    const send = page.getByRole('button', { name: 'Email Me A Sign-In Link' })
    await tabTo(page, send)
    await page.keyboard.press('Enter')

    const checkEmail = page.getByRole('heading', { level: 1 })
    await expect(checkEmail).toHaveText('Check Your Email')
    await expect(checkEmail).toBeFocused()

    await page.goto(await readSignInLink(accounts(), email))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Confirm Sign-In')
    const keep = page.getByRole('button', { name: 'Keep me signed in on this device' })
    // The choices render once session status resolves; Tab only after they are there.
    await expect(keep).toBeVisible()
    await expect(page.getByRole('button', { name: 'Sign in only this time' })).toBeVisible()
    await tabTo(page, keep)
    await page.keyboard.press('Enter')

    await expect(page.getByRole('button', { name: 'Sign Out' })).toBeVisible()
    // The header shows the session before the router leaves the confirm page.
    await expect(page).toHaveURL((url) => url.pathname === '/')
    await expectSessionCookies(page.context(), accounts(), 'signed-in')
  })

  test('reauthentication confirms the same account and keeps the session', async ({ page }) => {
    const email = uniqueEmail('reauth')
    await signIn(page, accounts(), { email })
    const before = await signedInUserId(page)

    await page.goto(
      new URL('/users/log-in?reason=reauthentication-required&returnUrl=%2Fcatalog%2Fmtg%2Fcards%3Fq%3Dalpha', accounts()).href,
    )
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Confirm It Is You')
    await expect(page.getByRole('status').filter({ hasText: 'For your security, sign in again to continue.' })).toBeVisible()
    const field = page.getByLabel('Email')
    await expect(field).toHaveValue(email)
    await expect(field).toHaveAttribute('readonly', '')
    await expect(page.getByRole('button', { name: 'Sign Out' })).toBeVisible()
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)

    await page.getByRole('button', { name: 'Email Me A Sign-In Link' }).click()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Check Your Email')

    await page.goto(await readSignInLink(accounts(), email, 2))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Confirm Sign-In')
    expectNoTokenInUrl(page.url())
    // Signed in already: one confirmation, no choice of how long to stay signed in. Checked once
    // the confirmation has rendered, so the absence is not just "not rendered yet".
    const confirm = page.getByRole('button', { name: 'Sign In', exact: true })
    await expect(confirm).toBeVisible()
    await expect(page.getByRole('button', { name: 'Keep me signed in on this device' })).toHaveCount(0)
    await expect(page.getByRole('button', { name: 'Sign in only this time' })).toHaveCount(0)
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)

    await confirm.click()

    await expect(page).toHaveURL(/\/catalog\/mtg\/cards\?q=alpha$/u)
    await expect(noticeStack(page)).toContainText('You are signed in.')
    await expect(catalogStatus(page)).toHaveText('Showing 2 cards for “alpha” on page 1.')
    await expect(page.getByRole('button', { name: 'Sign Out' })).toBeVisible()
    await expectSessionCookies(page.context(), accounts(), 'signed-in')
    await expectNoClientSecrets(page, 'signed-in')
    expect(await signedInUserId(page), 'the same account after reauthentication').toBe(before)
  })

  test('identity unavailable replaces the page, and a keyboard retry restores it with focus on its heading', async ({
    page,
    request,
  }) => {
    await signIn(page, accounts(), { email: uniqueEmail('unavailable') })
    // A real problem body from this server (the cookie-less request fixture is anonymous),
    // turned into an identity outage on session status.
    const unauthenticated = await realProblem(request, new URL(catalogListPath, accounts()).href, 401)
    expect(unauthenticated['type']).toBe('urn:grimoire:problem:unauthenticated')
    const sessionStatus = '**/app-api/account/session'
    await page.route(sessionStatus, (route) =>
      route.request().method() === 'GET'
        ? route.fulfill({
            status: 503,
            contentType: 'application/problem+json',
            body: JSON.stringify({
              ...unauthenticated,
              status: 503,
              title: 'Sign-in is unavailable.',
              type: 'urn:grimoire:problem:identity-unavailable',
            }),
          })
        : route.fallback(),
    )

    await page.goto(new URL('/catalog/mtg/cards', accounts()).href)

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Sign-In Is Unavailable')
    await expect(page.getByRole('heading', { level: 1, name: 'MTG Catalog' })).toHaveCount(0)
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)

    await page.unroute(sessionStatus)
    const retry = page.getByRole('button', { name: 'Try Again' })
    await tabTo(page, retry)
    await page.keyboard.press('Enter')

    const restored = page.getByRole('heading', { level: 1, name: 'MTG Catalog' })
    await expect(restored).toBeVisible()
    await expect(restored).toBeFocused()
    await expect(page.getByRole('button', { name: 'Sign Out' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Try Again' })).toHaveCount(0)
  })
})
