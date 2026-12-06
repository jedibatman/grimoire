import type { Page } from '@playwright/test'

import { appAnnouncer } from './support/collection'
import { expect, expectStayingNotice, noticeStack, realProblem, server, test } from './support/fixtures'

// Analytics dashboard journeys (design Decisions 14 and 18). The premium fixture users
// (`analyticsFixture`) sign in once per project through their stored sessions and never change
// their collections. Each test re-dates the fixture to the current UTC day first
// (`analyticsFixtureDay`), so each one's latest snapshot is dated today, even in a run that crosses
// midnight UTC, and a load reports it present ("Already current") and captures nothing. Visits to `/cards` still record
// product events, so no journey asserts exact event counts for these users. The free member is the default stored session.
// Failures and the mid-session `403` are answered by `page.route` from a real problem body, so no
// fixture user's tier changes.

const dashboardPath = '/app-api/analytics/dashboard'
const deniedMessage = 'Premium analytics are not enabled for your account yet. Ask an operator to grant analytics access.'
const loadFailureMessage = 'Premium analytics could not be loaded right now. Please try again from your collection page.'
const waitingMessage = 'Need at least two daily snapshots before movers and losers can stabilize.'
const unpricedConcentration = 'Add priced positions to see concentration share instead of an empty state.'

function at(path: string): string {
  return new URL(path, server('available')).href
}

function region(page: Page, name: string) {
  return page.getByRole('region', { name, exact: true })
}

function tile(page: Page, id: string) {
  return page.getByTestId(`analytics-tile-${id}`)
}

/** Each body row's cells as text, row header first. */
async function bodyRows(page: Page, regionName: string): Promise<string[][]> {
  const rows = region(page, regionName).getByRole('table').locator('tbody tr')
  return rows.evaluateAll((elements) =>
    elements.map((row) =>
      [...row.querySelectorAll('th, td')].map((cell) =>
        [...cell.childNodes]
          .map((node) => node.textContent ?? '')
          .join(' ')
          .replace(/\s+/gu, ' ')
          .trim(),
      ),
    ),
  )
}

async function expectLoaded(page: Page): Promise<void> {
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Premium Analytics')
  await expect(page.locator('.analytics-status')).toHaveText("Premium analytics loaded. Today's snapshot: Already current.")
}

/** Answers the dashboard with a real problem body from this server, reshaped. */
async function answerDashboard(page: Page, status: number, overrides: Record<string, unknown>): Promise<void> {
  const body = JSON.stringify({ ...(await realProblem(page.request, at('/app-api/nope'), 404)), status, ...overrides })
  await page.route(
    (url) => url.pathname === dashboardPath,
    (route) => route.fulfill({ status, contentType: 'application/problem+json', body }),
  )
}

test.describe('analytics, history fixture user (read only)', () => {
  test.use({ catalogServer: 'available', catalogAccount: 'analytics-history' })

  test('the header link opens the dashboard: tiles, history, movement, and concentration', async ({ page }) => {
    await page.goto(at('/cards'))
    await page.getByRole('navigation', { name: 'Primary Navigation' }).getByRole('link', { name: 'Analytics', exact: true }).click()
    await expect(page).toHaveURL(at('/analytics'))
    await expectLoaded(page)

    await expect(tile(page, 'latest-value')).toContainText('$25.42')
    await expect(tile(page, 'latest-value')).toContainText(
      /MTG prices (refreshed .+\.|last refreshed .+ and may be stale\.)|No successful pricing refresh has completed yet\./u,
    )
    await expect(tile(page, 'snapshot-window')).toContainText('4')
    await expect(tile(page, 'pricing-coverage')).toContainText('3')
    await expect(tile(page, 'todays-snapshot')).toContainText('Already current')

    // History newest first.
    expect((await bodyRows(page, 'Recent Daily Value')).map((row) => row[1])).toEqual(['$25.42', '$23.08', '$21.50', '$8.00'])

    // One mover and one loser against yesterday; the unchanged nonfoil Bolt is in neither.
    const movers = await bodyRows(page, 'Top Movers')
    expect(movers).toHaveLength(1)
    expect(movers[0]?.[0]).toMatch(/^Lightning Bolt TLE • 32 • Foil • Near Mint • Compared to /u)
    expect(movers[0]?.slice(1)).toEqual(['+$2.85 (increase)', '$12.85'])
    const losers = await bodyRows(page, 'Top Losers')
    expect(losers).toHaveLength(1)
    expect(losers[0]?.[0]).toMatch(/^Wastes FIN • 309 • Nonfoil • Near Mint • Compared to /u)
    expect(losers[0]?.slice(1)).toEqual(['-$0.51 (decrease)', '$2.19'])

    expect(await bodyRows(page, 'Concentration')).toEqual([
      ['Lightning Bolt TLE • 32 • Foil • Near Mint', '50.6%', '$12.85'],
      ['Lightning Bolt TLE • 32 • Nonfoil • Near Mint', '40.8%', '$10.38'],
      ['Wastes FIN • 309 • Nonfoil • Near Mint', '8.6%', '$2.19'],
    ])

    // A refresh loads again and still writes nothing; Back to collection leaves.
    await page.reload()
    await expectLoaded(page)
    await page.getByRole('link', { name: 'Back to collection' }).click()
    await expect(page).toHaveURL(at('/cards'))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Collection')
  })

  test('a 403 while the cached status still reports the capability leaves for the collection with the denial', async ({ page }) => {
    await answerDashboard(page, 403, { type: 'urn:grimoire:problem:forbidden', title: 'Forbidden' })
    await page.goto(at('/analytics'))

    await expect(page).toHaveURL(at('/cards'))
    await expect(appAnnouncer(page)).toHaveText(deniedMessage)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Collection')
    // The notice outlives the redirect: it shows on the collection page and stays.
    await expectStayingNotice(page, deniedMessage)
  })

  test('a 503 analytics-unavailable leaves for the collection with the load-failure message', async ({ page }) => {
    await answerDashboard(page, 503, {
      type: 'urn:grimoire:problem:analytics-unavailable',
      title: 'Analytics is unavailable.',
      analyticsState: 'capture-failed',
    })
    await page.goto(at('/analytics'))

    await expect(page).toHaveURL(at('/cards'))
    await expect(appAnnouncer(page)).toHaveText(loadFailureMessage)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Collection')
    await expectStayingNotice(page, loadFailureMessage)
  })

  test('an unexpected 500 leaves for the collection with the load-failure message', async ({ page }) => {
    await answerDashboard(page, 500, {
      type: 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1',
      title: 'An error occurred while processing your request.',
    })
    await page.goto(at('/analytics'))

    await expect(page).toHaveURL(at('/cards'))
    await expect(appAnnouncer(page)).toHaveText(loadFailureMessage)
    await expect(noticeStack(page)).toContainText(loadFailureMessage)
  })
})

test.describe('analytics, single-snapshot fixture user (read only)', () => {
  test.use({ catalogServer: 'available', catalogAccount: 'analytics-single' })

  test('one snapshot: both movement empty messages, and concentration of the two priced groups', async ({ page }) => {
    await page.goto(at('/analytics'))
    await expectLoaded(page)

    await expect(tile(page, 'latest-value')).toContainText('$5.92')
    await expect(tile(page, 'snapshot-window')).toContainText('1')
    await expect(region(page, 'Top Movers').getByText(waitingMessage)).toBeVisible()
    await expect(region(page, 'Top Losers').getByText(waitingMessage)).toBeVisible()
    await expect(region(page, 'Top Movers').getByRole('table')).toHaveCount(0)
    expect((await bodyRows(page, 'Concentration')).map((row) => row.slice(1))).toEqual([
      ['87.7%', '$5.19'],
      ['12.3%', '$0.73'],
    ])
  })
})

test.describe('analytics, unpriced fixture user (read only)', () => {
  test.use({ catalogServer: 'available', catalogAccount: 'analytics-unpriced' })

  test('no priced position: zero value, no signed amounts, and the concentration empty state', async ({ page }) => {
    await page.goto(at('/analytics'))
    await expectLoaded(page)

    await expect(tile(page, 'latest-value')).toContainText('$0.00')
    await expect(tile(page, 'latest-value')).toContainText('No priced groups were captured in that snapshot.')
    await expect(tile(page, 'pricing-coverage')).toContainText('0')
    await expect(region(page, 'Concentration').getByText(unpricedConcentration)).toBeVisible()
    await expect(page.locator('.analytics-page')).not.toContainText('+$')
    await expect(page.locator('.analytics-page')).not.toContainText('-$')
  })
})

test.describe('analytics, empty fixture user (read only)', () => {
  test.use({ catalogServer: 'available', catalogAccount: 'analytics-empty' })

  test('no cards: one empty snapshot in the history and every empty state', async ({ page }) => {
    await page.goto(at('/analytics'))
    await expectLoaded(page)

    await expect(tile(page, 'latest-value')).toContainText('$0.00')
    expect((await bodyRows(page, 'Recent Daily Value')).map((row) => row.slice(1))).toEqual([['$0.00', '0', '0', '0']])
    await expect(region(page, 'Top Movers').getByText(waitingMessage)).toBeVisible()
    await expect(region(page, 'Concentration').getByText(unpricedConcentration)).toBeVisible()
  })
})

test.describe('analytics, free member', () => {
  test.use({ catalogServer: 'available' })

  test('a direct visit goes to the collection with the denial and sends no dashboard request', async ({ page }) => {
    const dashboardRequests: string[] = []
    page.on('request', (request) => {
      if (new URL(request.url()).pathname === dashboardPath) {
        dashboardRequests.push(request.method())
      }
    })

    await page.goto(at('/cards'))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Collection')
    await expect(page.getByRole('navigation', { name: 'Primary Navigation' }).getByRole('link', { name: 'Analytics', exact: true })).toHaveCount(0)

    await page.goto(at('/analytics'))
    await expect(page).toHaveURL(at('/cards'))
    await expect(appAnnouncer(page)).toHaveText(deniedMessage)
    await expect(noticeStack(page)).toContainText(deniedMessage)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Collection')
    expect(dashboardRequests).toEqual([])
  })
})

test.describe('analytics, anonymous', () => {
  test('a direct visit goes to sign-in with the analytics path kept', async ({ page }) => {
    await page.goto(at('/analytics'))

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Sign In Or Create Your Account')
    const url = new URL(page.url())
    expect(url.pathname).toBe('/users/log-in')
    expect(url.searchParams.get('returnUrl')).toBe('/analytics')
    expect(url.searchParams.get('reason')).toBe('sign-in-required')
  })
})
