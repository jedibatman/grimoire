import type { APIResponse, Page, Route } from '@playwright/test'

import {
  closeAccountMenu,
  expect,
  expectAxeClean,
  expectNoClientSecrets,
  expectStayingNotice,
  openAccountMenu,
  realProblem,
  server,
  signIn,
  storedSession,
  test,
  uniqueEmail,
} from './support/fixtures'
import { administratorEmail, seedConfirmedUser } from './support/stack'

// The operator console's product-access and usage sections, on `accounts`, where the seeded
// administrator lives. Every tier or role change is made on a fresh `uniqueEmail` account, never
// on the seeded administrator. Usage counts are shared by every journey on the server and change
// as events are recorded, so no journey asserts an exact count from a real read.

const usagePath = '/app-api/admin/analytics/usage'
const deniedMessage = 'You do not have access to that page.'

function at(path: string): string {
  return new URL(path, server('accounts')).href
}

function productAccess(page: Page) {
  return page.getByTestId('admin-section-product-access')
}

function usage(page: Page) {
  return page.getByTestId('admin-section-usage')
}

/**
 * Whether the open account menu holds an Admin link. A closed menu renders no item, so the check
 * opens it and sees Settings there before it reads Admin; it closes the menu again so the panel
 * covers nothing the test presses next.
 */
async function expectAdminLink(page: Page, shown: boolean): Promise<void> {
  const menu = await openAccountMenu(page)
  await expect(menu.getByRole('link', { name: 'Settings', exact: true })).toBeVisible()
  await expect(menu.getByRole('link', { name: 'Admin', exact: true })).toHaveCount(shown ? 1 : 0)
  await closeAccountMenu(page)
}

async function lookUp(page: Page, email: string): Promise<void> {
  await productAccess(page).getByLabel('User email').fill(email)
  await productAccess(page).getByRole('button', { name: 'Load Product Access' }).click()
}

async function saveAccess(page: Page, change: { tier?: 'Free' | 'Premium'; admin?: 'Standard user' | 'Internal admin' }): Promise<void> {
  const subject = page.getByTestId('admin-product-access-subject')
  if (change.tier !== undefined) {
    await subject.getByLabel('Product tier', { exact: true }).selectOption({ label: change.tier })
  }
  if (change.admin !== undefined) {
    await subject.getByLabel('Internal admin', { exact: true }).selectOption({ label: change.admin })
  }
  await subject.getByRole('button', { name: 'Save Product Access' }).click()
}

const usageSources = ['productEvents', 'analyticsSnapshots'] as const
const steadyAttempts = 5

/**
 * The real usage answer, read again while a source reports `error`, up to `steadyAttempts`
 * reads. The server answers a source as `error` when its query runs over a 250 ms bound, which a
 * busy machine can cause, and the backend tests cover that bound. These journeys check what the
 * console shows for a real answer, so they tolerate an intermittent source error on purpose; a
 * degraded source is made by reshaping the steady body, never by waiting for a real timeout. A
 * source that keeps failing still reaches the page on the last read. Each read is the route's own
 * fetch, so the page still makes one request.
 */
async function fetchSteadyUsage(route: Route): Promise<{ response: APIResponse; body: Record<string, unknown> }> {
  for (let attempt = 1; ; attempt += 1) {
    const response = await route.fetch()
    const body = (await response.json()) as Record<string, unknown>
    const degraded = usageSources.some((source) => (body?.[source] as { status?: string } | undefined)?.status === 'error')
    if (!degraded || attempt === steadyAttempts) {
      return { response, body }
    }
    await new Promise((resolve) => setTimeout(resolve, 250))
  }
}

/** Answers every usage read with the steady real body, changed by `change` when given. */
async function steadyUsage(
  page: Page,
  change: (body: Record<string, unknown>) => Record<string, unknown> = (body) => body,
): Promise<void> {
  await page.route(
    (url) => url.pathname === usagePath,
    async (route: Route) => {
      const { response, body } = await fetchSteadyUsage(route)
      await route.fulfill({ response, body: JSON.stringify(change(body)) })
    },
  )
}

test.describe('product access and usage, administrator', () => {
  test.use({ catalogServer: 'accounts', catalogAccount: 'administrator' })

  test('a lookup by email loads the subject, and saving Premium grants the analytics capability', async ({ page, browser }) => {
    const email = uniqueEmail('product-access-tier')
    seedConfirmedUser('accounts', email)

    await page.goto(at('/admin'))
    await expect(productAccess(page).getByTestId('admin-product-access-empty')).toHaveText(
      'Load a user to inspect their current tier, capabilities, and internal admin state.',
    )

    // The server trims and lowercases the email.
    await lookUp(page, `  ${email.toUpperCase()}  `)
    await expect(page.getByTestId('admin-product-access-outcome')).toHaveText(`Loaded product access for ${email}.`)
    const subject = page.getByTestId('admin-product-access-subject')
    await expect(subject.getByRole('heading', { level: 3 })).toHaveText(email)
    await expect(subject).toContainText('No premium-only capabilities enabled.')
    await expect(subject).toContainText('No internal admin access.')
    await expectAxeClean(page)

    await saveAccess(page, { tier: 'Premium' })
    await expect(page.getByTestId('admin-product-access-outcome')).toHaveText(`Updated product access for ${email}.`)
    await expect(subject.locator('dt', { hasText: 'Tier' }).locator('xpath=following-sibling::dd[1]')).toHaveText('Premium')
    await expect(subject.locator('dt', { hasText: 'Capabilities' }).locator('xpath=following-sibling::dd[1]')).toHaveText('Analytics')
    await expect(subject.getByLabel('Product tier', { exact: true })).toHaveValue('premium')

    // A fresh read of the same account shows the saved tier.
    await page.reload()
    await lookUp(page, email)
    await expect(subject.locator('dt', { hasText: 'Capabilities' }).locator('xpath=following-sibling::dd[1]')).toHaveText('Analytics')
    await expectNoClientSecrets(page, 'signed-in')

    // That user's next visit to `/analytics` loads the dashboard. Their collection is empty, so the
    // load captures today's empty snapshot.
    // A context made here inherits the test's stored administrator session; start this one empty.
    const user = await browser.newContext({ storageState: { cookies: [], origins: [] } })
    try {
      const userPage = await user.newPage()
      await signIn(userPage, server('accounts'), { email })
      await userPage.goto(at('/analytics'))
      await expect(userPage.getByRole('heading', { level: 1 })).toHaveText('Premium Analytics')
      await expect(userPage.getByRole('table', { name: 'Daily snapshots, newest first' })).toBeVisible()
      // The first load today captures the snapshot.
      await expect(userPage.locator('.analytics-status')).toHaveText("Premium analytics loaded. Today's snapshot: Captured now.")
      await expect(userPage).toHaveURL(at('/analytics'))
    } finally {
      await user.close()
    }
  })

  test('lookup validation and an unknown email stay beside the email field, announced', async ({ page }) => {
    await page.goto(at('/admin'))
    const input = productAccess(page).getByLabel('User email')

    await lookUp(page, 'not-an-email')
    await expect(page.getByTestId('admin-product-access-alert')).toHaveText('Enter a valid user email to inspect product access.')
    await expect(input).toHaveAttribute('aria-invalid', 'true')
    await expect(page.locator('#admin-product-access-email-error')).toHaveText('must have the @ sign and no spaces')
    await expect(input).toBeFocused()
    await expect(productAccess(page).getByTestId('admin-product-access-empty')).toBeVisible()
    await expectAxeClean(page)

    const missing = uniqueEmail('product-access-missing')
    await lookUp(page, missing)
    await expect(page.getByTestId('admin-product-access-alert')).toHaveText(`No user was found for ${missing}.`)
    await expect(page.locator('#admin-product-access-email-error')).toHaveText(`No user was found for ${missing}.`)
    await expect(input).toBeFocused()
    await expect(productAccess(page).getByTestId('admin-product-access-empty')).toBeVisible()
  })

  test('looking up the administrator shows Internal admin without changing anything', async ({ page }) => {
    await page.goto(at('/admin'))
    await lookUp(page, administratorEmail)
    const subject = page.getByTestId('admin-product-access-subject')
    await expect(subject).toContainText('Internal admin access enabled.')
    await expect(subject.getByLabel('Internal admin', { exact: true }).locator('option:checked')).toHaveText('Internal admin')
  })

  test('the usage section loads on its own read with both sources and the activity feed', async ({ page }) => {
    const reads: string[] = []
    page.on('request', (request) => {
      if (new URL(request.url()).pathname === usagePath) {
        reads.push(request.method())
      }
    })
    await steadyUsage(page)
    await page.goto(at('/admin'))

    const events = usage(page).getByTestId('admin-usage-card-product-events')
    const snapshots = usage(page).getByTestId('admin-usage-card-analytics-snapshots')
    await expect(events.getByText('Available', { exact: true })).toBeVisible()
    await expect(snapshots.getByText('Available', { exact: true })).toBeVisible()
    await expect(snapshots.locator('dt', { hasText: 'Waiting retries' }).locator('xpath=following-sibling::dd[1]')).toHaveText(/^\d+$/u)
    await expect(snapshots.locator('dt', { hasText: 'Abandoned retries' }).locator('xpath=following-sibling::dd[1]')).toHaveText(/^\d+$/u)
    await expect(usage(page).getByTestId('admin-usage-degraded')).toHaveCount(0)
    // The feed lists rows, or says none were recorded; the rows depend on what the server holds.
    await expect(
      usage(page).getByRole('list', { name: 'Recent usage activity' }).or(usage(page).getByTestId('admin-usage-activity-empty')),
    ).toBeVisible()
    expect(reads).toEqual(['GET'])
    await expectAxeClean(page)

    // No push updates: focus does not read usage again; Reload Usage does.
    await page.evaluate(() => {
      window.dispatchEvent(new Event('focus'))
      window.dispatchEvent(new Event('visibilitychange'))
    })
    await page.waitForTimeout(500)
    expect(reads).toEqual(['GET'])
    // Waiting for the answer, not just the request, lets the route finish before the page closes.
    const reloaded = page.waitForResponse((response) => new URL(response.url()).pathname === usagePath)
    await usage(page).getByRole('button', { name: 'Reload Usage' }).click()
    await reloaded
    expect(reads).toEqual(['GET', 'GET'])
  })

  test('a failed product-event source is named as degraded, not zero, and the snapshot source and retries remain', async ({
    page,
  }) => {
    await steadyUsage(page, (body) => ({
      ...body,
      productEvents: { status: 'error', count: 0, distinctUsers: 0, latestAt: null, recent: [] },
      recentActivity: (body['recentActivity'] as { source: string }[]).filter((row) => row.source !== 'product_event'),
    }))
    await page.goto(at('/admin'))

    await expect(usage(page).getByTestId('admin-usage-degraded')).toHaveText(
      'Product events could not be loaded. The remaining usage data is still shown below.',
    )
    const events = usage(page).getByTestId('admin-usage-card-product-events')
    await expect(events.getByText('Unavailable', { exact: true }).first()).toBeVisible()
    await expect(events.locator('dt', { hasText: 'Recent window' }).locator('xpath=following-sibling::dd[1]')).toHaveText('—')
    await expect(events).not.toContainText('No product events were recorded')
    const snapshots = usage(page).getByTestId('admin-usage-card-analytics-snapshots')
    await expect(snapshots.getByText('Available', { exact: true })).toBeVisible()
    await expect(snapshots.locator('dt', { hasText: 'Waiting retries' }).locator('xpath=following-sibling::dd[1]')).toHaveText(/^\d+$/u)
    await expect(page.getByRole('heading', { level: 2, name: 'Cross-Domain Summaries' })).toBeVisible()
    await expectAxeClean(page)
  })

  test('an unavailable analytics feature degrades the usage section alone', async ({ page }) => {
    const unavailable = JSON.stringify({
      ...(await realProblem(page.request, at('/app-api/nope'), 404)),
      status: 503,
      title: 'Analytics is unavailable.',
      type: 'urn:grimoire:problem:analytics-unavailable',
      analyticsState: 'absent',
    })
    await page.route(
      (url) => url.pathname === usagePath,
      (route) => route.fulfill({ status: 503, contentType: 'application/problem+json', body: unavailable }),
    )
    await page.goto(at('/admin'))

    await expect(usage(page).getByTestId('admin-usage-failed')).toContainText(
      'Usage telemetry is degraded right now. Retry the page or inspect the server logs before trusting usage counts.',
    )
    await expect(page.getByRole('heading', { level: 2, name: 'Cross-Domain Summaries' })).toBeVisible()
    await expect(productAccess(page).getByLabel('User email')).toBeVisible()
  })
})

test.describe('product access, self-demotion', () => {
  test('a second administrator who removes their own admin access is told why and sent home', async ({ page, browser }, testInfo) => {
    // The seeded administrator stays the only one the suite relies on: this journey makes a fresh
    // account an administrator, through the console, and that account then removes itself.
    const email = uniqueEmail('product-access-self')
    await signIn(page, server('accounts'), { email })
    await expectAdminLink(page, false)

    const administrator = await browser.newContext({
      storageState: await storedSession(browser, testInfo.project.name, 'accounts', 'administrator'),
    })
    try {
      const consolePage = await administrator.newPage()
      await consolePage.goto(at('/admin'))
      await lookUp(consolePage, email)
      await expect(consolePage.getByTestId('admin-product-access-subject')).toContainText('No internal admin access.')
      await saveAccess(consolePage, { admin: 'Internal admin' })
      await expect(consolePage.getByTestId('admin-product-access-outcome')).toHaveText(`Updated product access for ${email}.`)
      await expect(consolePage.getByTestId('admin-product-access-subject')).toContainText('Internal admin access enabled.')
    } finally {
      await administrator.close()
    }

    // The new administrator opens the console and removes their own admin access.
    await page.goto(at('/admin'))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Operator Console')
    await expectAdminLink(page, true)
    await lookUp(page, email)
    await expect(page.getByTestId('admin-product-access-subject')).toContainText('Internal admin access enabled.')
    await saveAccess(page, { admin: 'Standard user' })

    await expect(page).toHaveURL(at('/'))
    await expect(page.getByTestId('app-announcer')).toHaveText(
      `Updated product access for ${email}. Your admin access was removed, so the admin console is closing.`,
    )
    await expectAdminLink(page, false)
    await expect(page.getByTestId('admin-section-product-access')).toHaveCount(0)

    // The console is closed to them now.
    await page.goto(at('/admin'))
    await expect(page).toHaveURL(at('/'))
    await expect(page.getByTestId('app-announcer')).toHaveText(deniedMessage)
    await expectStayingNotice(page, deniedMessage)
  })
})
