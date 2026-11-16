import type { APIRequestContext, Page } from '@playwright/test'

import {
  expect,
  expectAxeClean,
  expectNoClientSecrets,
  expectNoHorizontalOverflow,
  expectNoTokenInUrl,
  readEmailChangeLink,
  readSignInLink,
  realProblem,
  server,
  signIn,
  tabTo,
  test,
  uniqueEmail,
} from './support/fixtures'
import { ageAuthentication } from './support/stack'

// Settings journeys sign in fresh on the account server: settings need a sign-in from the last
// ten minutes, and every authentication replaces the session row.
const accounts = () => server('accounts')
const settingsPath = '/users/settings'

/** Every checked state: no serious accessibility finding and no sideways scrolling. */
async function expectCleanState(page: Page): Promise<void> {
  await expectAxeClean(page)
  await expectNoHorizontalOverflow(page)
}

interface SessionStatus {
  authenticated: boolean
  userId?: string
  email?: string | null
  recentAuthenticationExpiresAt?: string | null
}

async function sessionStatus(page: Page): Promise<SessionStatus> {
  const response = await page.request.get(new URL('/app-api/account/session', accounts()).href)
  expect(response.status()).toBe(200)
  return (await response.json()) as SessionStatus
}

/** The saved locale of the account this page's context is signed in as. */
async function settingsLocale(page: Page): Promise<string> {
  const response = await page.request.get(new URL('/app-api/account/settings', accounts()).href)
  expect(response.status()).toBe(200)
  return ((await response.json()) as { locale: string }).locale
}

/** Signs in fresh and lands on settings. */
async function openSettings(page: Page, email: string): Promise<void> {
  await signIn(page, accounts(), { email, returnUrl: settingsPath })
  await expect(page).toHaveURL(new RegExp(`${settingsPath}$`, 'u'))
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Account Settings')
  await expect(page.getByLabel('Email', { exact: true })).toHaveValue(email)
}

/** Ages this account's sign-in past the ten-minute window and proves the server sees it. */
async function ageSignIn(page: Page, email: string): Promise<void> {
  ageAuthentication('accounts', email, 11)
  const status = await sessionStatus(page)
  expect(status.authenticated).toBe(true)
  expect(Date.parse(status.recentAuthenticationExpiresAt ?? '')).toBeLessThan(Date.now())
}

/** Requests an email change from settings and returns the mailed link and its token. */
async function requestEmailChange(page: Page, newEmail: string): Promise<{ link: string; token: string }> {
  await page.getByLabel('Email', { exact: true }).fill(newEmail)
  await page.getByRole('button', { name: 'Change Email' }).click()
  await expect(page.getByTestId('email-status')).not.toHaveText('')
  const link = await readEmailChangeLink(accounts(), newEmail)
  return { link, token: new URL(link).pathname.split('/').at(-1) ?? '' }
}

/** A problem body the server really sends, retyped as identity-unavailable. */
async function identityUnavailable(request: APIRequestContext): Promise<string> {
  const unauthenticated = await realProblem(request, new URL('/app-api/account/settings', accounts()).href, 401)
  return JSON.stringify({
    ...unauthenticated,
    status: 503,
    title: 'Sign-in is unavailable.',
    type: 'urn:grimoire:problem:identity-unavailable',
  })
}

/**
 * Moves to `path` inside the running app, as a history navigation does, and proves no new
 * document loaded: anything held in memory, such as a link token, would have survived.
 */
async function navigateInApp(page: Page, path: string): Promise<void> {
  await page.evaluate((target) => {
    Object.assign(window, { sameDocumentMarker: true })
    window.history.pushState(null, '', target)
    window.dispatchEvent(new PopStateEvent('popstate', { state: null }))
  }, path)
  await expect(page).toHaveURL(new RegExp(`${path}$`, 'u'))
  expect(await page.evaluate(() => 'sameDocumentMarker' in window)).toBe(true)
}

/** The sign-in page's status line. */
function signInStatus(page: Page, text: string) {
  return page.getByRole('status').filter({ hasText: text })
}

/** Reauthenticates with the next mailed link, from the sign-in page, and lands where it returns. */
async function reauthenticate(page: Page, email: string, linkNumber: number): Promise<void> {
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Confirm It Is You')
  await page.getByRole('button', { name: 'Email Me A Sign-In Link' }).click()
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Check Your Email')
  await page.goto(await readSignInLink(accounts(), email, linkNumber))
  await page.getByRole('button', { name: 'Sign In', exact: true }).click()
  await expect(page).not.toHaveURL(/\/users\/log-in/u)
}

test.describe('settings', () => {
  test('changes the locale and confirms an email change through the mailed link', async ({ page }) => {
    const email = uniqueEmail('settings')
    const newEmail = uniqueEmail('settings-new')
    await openSettings(page, email)
    await expect(page.getByTestId('identities-region')).toBeVisible()
    await expect(page.locator('input[type="password"]')).toHaveCount(0)
    await expectNoClientSecrets(page, 'signed-in')
    await expectCleanState(page)

    // Locale: saved in place, announced, focus stays on the button, and it persists.
    await page.getByLabel('Locale', { exact: true }).selectOption('en-GB')
    const saveLocale = page.getByRole('button', { name: 'Save Locale' })
    await saveLocale.click()
    await expect(page.getByTestId('locale-status')).toHaveText('Locale updated successfully.')
    await expect(saveLocale).toBeFocused()
    await expectCleanState(page)
    await page.reload()
    await expect(page.getByLabel('Locale', { exact: true })).toHaveValue('en-GB')

    // Email change: requested in place; the account email stays until the link is confirmed.
    await page.getByLabel('Email', { exact: true }).fill(newEmail)
    const change = page.getByRole('button', { name: 'Change Email' })
    await change.click()
    await expect(page.getByTestId('email-status')).toHaveText(
      'A link to confirm your email change has been sent to the new address.',
    )
    await expect(change).toBeFocused()
    expect((await sessionStatus(page)).email).toBe(email)
    await expectCleanState(page)

    const link = await readEmailChangeLink(accounts(), newEmail)
    const token = new URL(link).pathname.split('/').at(-1) ?? ''
    await page.goto(link)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Confirm Email Change')
    expect(new URL(page.url()).pathname).toBe('/users/settings/confirm-email')
    expectNoTokenInUrl(page.url())
    expect(await page.evaluate(() => JSON.stringify(window.history.state))).not.toContain(token)
    await expectCleanState(page)

    await page.getByRole('button', { name: 'Confirm Email Change' }).click()

    const heading = page.getByRole('heading', { level: 1 })
    await expect(heading).toHaveText('Account Settings')
    await expect(heading).toBeFocused()
    await expect(page.getByTestId('settings-notice')).toHaveText('Email changed successfully.')
    await expect(page.getByLabel('Email', { exact: true })).toHaveValue(newEmail)
    expect((await sessionStatus(page)).email).toBe(newEmail)
    await expectNoClientSecrets(page, 'signed-in')
    await expectCleanState(page)

    // The link is single use.
    await page.goto(link)
    await page.getByRole('button', { name: 'Confirm Email Change' }).click()
    const alert = page.getByRole('alert')
    await expect(alert).toHaveText('Email change link is invalid or it has expired.')
    await expect(alert).toBeFocused()
    await expect(page.getByRole('link', { name: 'Return To Settings' })).toBeVisible()
    await expectCleanState(page)
  })

  test('shows a server field error on the email field', async ({ page }) => {
    const email = uniqueEmail('settings-invalid')
    await openSettings(page, email)

    // Unchanged: the server says so on the field.
    await page.getByRole('button', { name: 'Change Email' }).click()

    const field = page.getByLabel('Email', { exact: true })
    const error = page.locator('#settings-email-error')
    await expect(error).not.toHaveText('')
    await expect(field).toHaveAttribute('aria-invalid', 'true')
    await expect(field).toHaveAttribute('aria-describedby', 'settings-email-error')
    await expect(field).toBeFocused()
    await expectCleanState(page)
  })

  test('saves the locale with the keyboard alone, with visible focus', async ({ page }) => {
    await openSettings(page, uniqueEmail('settings-keyboard'))
    const heading = page.getByRole('heading', { level: 1 })
    await heading.focus()

    const locale = page.getByLabel('Locale', { exact: true })
    const before = await locale.inputValue()
    // Type-ahead picks the other option on every platform; on macOS an arrow key opens the
    // native list instead of changing the value.
    const other = await locale.evaluate((select: HTMLSelectElement) =>
      [...select.options].find((option) => !option.selected)?.text ?? '',
    )
    await tabTo(page, locale)
    await page.keyboard.type(other)
    const chosen = await locale.inputValue()
    expect(chosen).not.toBe(before)
    const save = page.getByRole('button', { name: 'Save Locale' })
    await tabTo(page, save)
    await page.keyboard.press('Enter')

    await expect(page.getByTestId('locale-status')).toHaveText('Locale updated successfully.')
    await expect(save).toBeFocused()
    expect(await settingsLocale(page)).toBe(chosen)
    await page.reload()
    await expect(page.getByLabel('Locale', { exact: true })).toHaveValue(chosen)
  })

  test('a stale sign-in goes to reauthentication and returns to settings', async ({ page }) => {
    const email = uniqueEmail('settings-stale')
    await openSettings(page, email)
    await ageSignIn(page, email)

    await page.goto(new URL(settingsPath, accounts()).href)

    await expect(signInStatus(page, 'For your security, sign in again to continue.')).toBeVisible()
    const logIn = new URL(page.url())
    expect(logIn.pathname).toBe('/users/log-in')
    expect(logIn.searchParams.get('reason')).toBe('reauthentication-required')
    expect(logIn.searchParams.get('returnUrl')).toBe(settingsPath)
    await expect(page.getByLabel('Email', { exact: true })).toHaveValue(email)
    await expectNoClientSecrets(page, 'signed-in')
    await expectCleanState(page)

    await reauthenticate(page, email, 2)

    await expect(page).toHaveURL(new RegExp(`${settingsPath}$`, 'u'))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Account Settings')
    await expect(page.getByLabel('Email', { exact: true })).toHaveValue(email)
  })

  test('a save refused for recency goes to reauthentication and says nothing was saved', async ({ page }) => {
    const email = uniqueEmail('settings-refused')
    await openSettings(page, email)
    await page.getByLabel('Locale', { exact: true }).selectOption('en-GB')
    await ageSignIn(page, email)

    await page.getByRole('button', { name: 'Save Locale' }).click()

    await expect(
      signInStatus(page, 'For your security, sign in again to continue. Nothing was saved, so make your change again afterward.'),
    ).toBeVisible()
    const logIn = new URL(page.url())
    expect(logIn.searchParams.get('reason')).toBe('reauthentication-required-unsaved')
    expect(logIn.searchParams.get('returnUrl')).toBe(settingsPath)
    await expectCleanState(page)
  })

  test('a stale email-change link is dropped unconsumed, and works when reopened after sign-in', async ({ page }) => {
    const email = uniqueEmail('settings-stale-link')
    await openSettings(page, email)
    const newEmail = uniqueEmail('settings-stale-link-new')
    const { link, token } = await requestEmailChange(page, newEmail)
    await ageSignIn(page, email)

    await page.goto(link)

    await expect(signInStatus(page, 'Sign in again, then reopen the link from your email.')).toBeVisible()
    const logIn = new URL(page.url())
    expect(logIn.pathname).toBe('/users/log-in')
    expect(logIn.searchParams.get('reason')).toBe('reopen-link')
    expect(logIn.searchParams.get('returnUrl')).toBe(settingsPath)
    expectNoTokenInUrl(page.url())
    expect(await page.evaluate(() => JSON.stringify(window.history.state))).not.toContain(token)
    await expectNoClientSecrets(page, 'signed-in')
    await expectCleanState(page)

    await reauthenticate(page, email, 2)
    await expect(page).toHaveURL(new RegExp(`${settingsPath}$`, 'u'))
    await expect(page.getByLabel('Email', { exact: true })).toHaveValue(email)

    // The confirm page holds no token now: it asks to reopen the link.
    await navigateInApp(page, '/users/settings/confirm-email')
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Confirm Email Change')
    await expect(page.getByRole('alert')).toHaveText('This link is no longer available here. Reopen it from your email.')
    await expect(page.getByRole('button', { name: 'Confirm Email Change' })).toHaveCount(0)

    // Nothing was consumed: the same link confirms when reopened.
    await page.goto(link)
    await page.getByRole('button', { name: 'Confirm Email Change' }).click()
    await expect(page.getByTestId('settings-notice')).toHaveText('Email changed successfully.')
    await expect(page.getByLabel('Email', { exact: true })).toHaveValue(newEmail)
  })

  test('a refreshed email-change confirmation asks to reopen the link', async ({ page }) => {
    const email = uniqueEmail('settings-refresh')
    const newEmail = uniqueEmail('settings-refresh-new')
    await openSettings(page, email)
    await page.goto((await requestEmailChange(page, newEmail)).link)
    await expect(page.getByRole('button', { name: 'Confirm Email Change' })).toBeVisible()

    await page.reload()

    // In place, with no forced reauthentication: the session is still fresh.
    await expect(page.getByRole('alert')).toHaveText('This link is no longer available here. Reopen it from your email.')
    expect(new URL(page.url()).pathname).toBe('/users/settings/confirm-email')
    await expect(page.getByRole('button', { name: 'Confirm Email Change' })).toHaveCount(0)
    await expect(page.getByRole('link', { name: 'Return To Settings' })).toBeVisible()
    expectNoTokenInUrl(page.url())
    await expectNoClientSecrets(page, 'signed-in')
    await expectCleanState(page)

    await page.goBack()
    expectNoTokenInUrl(page.url())
  })

  test('a confirmation refused for recency drops the token unconsumed, and the link works after sign-in', async ({ page }) => {
    const email = uniqueEmail('settings-confirm-stale')
    await openSettings(page, email)
    const newEmail = uniqueEmail('settings-confirm-stale-new')
    const { link, token } = await requestEmailChange(page, newEmail)
    await page.goto(link)
    const confirm = page.getByRole('button', { name: 'Confirm Email Change' })
    await expect(confirm).toBeVisible()
    // The page opened inside the ten-minute window, which closes before the submit.
    await ageSignIn(page, email)

    await confirm.click()

    await expect(signInStatus(page, 'Sign in again, then reopen the link from your email.')).toBeVisible()
    const logIn = new URL(page.url())
    expect(logIn.pathname).toBe('/users/log-in')
    expect(logIn.searchParams.get('reason')).toBe('reopen-link')
    expect(logIn.searchParams.get('returnUrl')).toBe(settingsPath)
    expectNoTokenInUrl(page.url())
    expect(await page.evaluate(() => JSON.stringify(window.history.state))).not.toContain(token)
    expect((await sessionStatus(page)).email).toBe(email)
    await expectNoClientSecrets(page, 'signed-in')
    await expectCleanState(page)

    await reauthenticate(page, email, 2)
    await expect(page).toHaveURL(new RegExp(`${settingsPath}$`, 'u'))
    await expect(page.getByLabel('Email', { exact: true })).toHaveValue(email)

    // The refused submit consumed nothing: the same link confirms now.
    await page.goto(link)
    await page.getByRole('button', { name: 'Confirm Email Change' }).click()
    await expect(page.getByTestId('settings-notice')).toHaveText('Email changed successfully.')
    await expect(page.getByLabel('Email', { exact: true })).toHaveValue(newEmail)
  })

  test('identity unavailable at confirmation shows an alert and keeps the link usable', async ({ page, request }) => {
    const email = uniqueEmail('settings-confirm-unavailable')
    await openSettings(page, email)
    const newEmail = uniqueEmail('settings-confirm-unavailable-new')
    const { link } = await requestEmailChange(page, newEmail)
    const body = await identityUnavailable(request)
    await page.goto(link)
    await page.route('**/app-api/account/email-changes/consume', (route) =>
      route.fulfill({ status: 503, contentType: 'application/problem+json', body }),
    )
    const confirm = page.getByRole('button', { name: 'Confirm Email Change' })

    await confirm.click()

    await expect(page.getByRole('alert')).toHaveText('Email change is unavailable right now. Try again in a moment.')
    await expect(confirm).toBeVisible()
    expect((await sessionStatus(page)).email).toBe(email)
    await expectCleanState(page)

    await page.unroute('**/app-api/account/email-changes/consume')
    await confirm.click()

    await expect(page.getByTestId('settings-notice')).toHaveText('Email changed successfully.')
    await expect(page.getByLabel('Email', { exact: true })).toHaveValue(newEmail)
  })

  test('identity unavailable while an email-change link opens drops its token unconsumed', async ({ page, request }) => {
    const email = uniqueEmail('settings-link-unavailable')
    await openSettings(page, email)
    const newEmail = uniqueEmail('settings-link-unavailable-new')
    const { link, token } = await requestEmailChange(page, newEmail)
    const body = await identityUnavailable(request)
    await page.route('**/app-api/account/session', (route) =>
      route.fulfill({ status: 503, contentType: 'application/problem+json', body }),
    )

    await page.goto(link)

    const heading = page.getByRole('heading', { level: 1 })
    await expect(heading).toHaveText('Sign-In Is Unavailable')
    expect(new URL(page.url()).pathname).toBe('/users/settings/confirm-email')
    expectNoTokenInUrl(page.url())
    expect(await page.evaluate(() => JSON.stringify(window.history.state))).not.toContain(token)
    await expectCleanState(page)

    // Identity recovers in the same document: the confirm page has nothing left to submit.
    await page.unroute('**/app-api/account/session')
    await page.getByRole('button', { name: 'Try Again' }).click()

    await expect(heading).toHaveText('Confirm Email Change')
    await expect(page.getByRole('alert')).toHaveText('This link is no longer available here. Reopen it from your email.')
    await expect(page.getByRole('button', { name: 'Confirm Email Change' })).toHaveCount(0)
    await expectCleanState(page)
    expect((await sessionStatus(page)).email).toBe(email)

    // Nothing was consumed: the same link confirms when reopened.
    await page.goto(link)
    await page.getByRole('button', { name: 'Confirm Email Change' }).click()
    await expect(page.getByTestId('settings-notice')).toHaveText('Email changed successfully.')
    await expect(page.getByLabel('Email', { exact: true })).toHaveValue(newEmail)
  })

  test('a save after another tab switched accounts applies nothing and says so', async ({ browser, context, page }) => {
    const emailA = uniqueEmail('settings-a')
    const emailB = uniqueEmail('settings-b')
    await openSettings(page, emailA)
    const localeBefore = await page.getByLabel('Locale', { exact: true }).inputValue()
    const otherLocale = localeBefore === 'en-GB' ? 'en-US' : 'en-GB'
    await page.getByLabel('Locale', { exact: true }).selectOption(otherLocale)

    // "Another tab" signs this browser in as B. It runs in its own context, against this one
    // server only, and its cookies replace this context's, so this page sees no focus event and
    // still holds A's form when it saves.
    const elsewhere = await browser.newContext()
    try {
      await signIn(await elsewhere.newPage(), accounts(), { email: emailB })
      await context.addCookies(await elsewhere.cookies())
    } finally {
      await elsewhere.close()
    }
    expect((await sessionStatus(page)).email).toBe(emailB)
    const localeOfB = await settingsLocale(page)

    await page.getByRole('button', { name: 'Save Locale' }).click()

    await expect(page.getByTestId('app-announcer')).toContainText('nothing was saved')
    await expect(page.getByLabel('Email', { exact: true })).toHaveValue(emailB)
    await expect(page.getByTestId('locale-status')).toHaveText('')
    // A's form was not applied to B.
    expect(await settingsLocale(page)).toBe(localeOfB)
    await expectCleanState(page)
  })

  test('identity unavailable on the settings read shows an alert and a retry', async ({ page, request }) => {
    await openSettings(page, uniqueEmail('settings-unavailable'))
    const body = await identityUnavailable(request)
    await page.route('**/app-api/account/settings', (route) =>
      route.fulfill({ status: 503, contentType: 'application/problem+json', body }),
    )

    await page.reload()

    await expect(page.getByTestId('settings-load-error')).toHaveText('Settings are unavailable right now. Try again in a moment.')
    await expect(page.getByLabel('Email', { exact: true })).toHaveCount(0)
    await expectCleanState(page)

    await page.unroute('**/app-api/account/settings')
    const retry = page.getByRole('button', { name: 'Try Again' })
    await tabTo(page, retry)
    await page.keyboard.press('Enter')

    await expect(page.getByLabel('Email', { exact: true })).toBeVisible()
    await expect(page.getByRole('heading', { level: 1 })).toBeFocused()
  })

  test('a rate-limited email change shows an alert and keeps the page', async ({ page }) => {
    const email = uniqueEmail('settings-limited')
    await openSettings(page, email)
    const field = page.getByLabel('Email', { exact: true })
    const change = page.getByRole('button', { name: 'Change Email' })
    const status = page.getByTestId('email-status')

    // The server allows three requests per user per window; the fourth is refused.
    for (let attempt = 1; attempt <= 3; attempt += 1) {
      await field.fill(uniqueEmail(`settings-limited-new-${String(attempt)}`))
      const accepted = page.waitForResponse(
        (response) => response.request().method() === 'POST' && new URL(response.url()).pathname === '/app-api/account/email-changes',
      )
      await change.click()
      expect((await accepted).status()).toBe(202)
      await expect(status).toHaveText('A link to confirm your email change has been sent to the new address.')
    }
    await field.fill(uniqueEmail('settings-limited-new-4'))

    await change.click()

    const error = page.getByTestId('email-error')
    await expect(error).toHaveText(/^Too many requests\. Try again in \d+ seconds\.$/u)
    await expect(status).toHaveText('')
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Account Settings')
    await expect(field).toBeVisible()
    expect((await sessionStatus(page)).email).toBe(email)
    await expectCleanState(page)
  })
})
