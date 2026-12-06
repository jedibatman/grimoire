import type { Page, Request } from '@playwright/test'

import {
  closeAccountMenu,
  expect,
  expectAxeClean,
  expectNoClientSecrets,
  expectSignedIn,
  expectSignedOut,
  expectStayingNotice,
  noticeStack,
  openAccountMenu,
  realProblem,
  server,
  test,
  withLock,
} from './support/fixtures'

// Operator console journeys. The administrator journeys run on `accounts` as the seeded
// administrator. E2e runs no worker (the web process never starts its scheduler), so every job
// queued here stays queued; each journey cancels the jobs it queues. The seed and pricing refresh
// jobs are one live job per server, so the journeys that queue them hold the `admin-jobs` lock,
// as the accessibility matrix rows that queue one do.

const consolePath = '/app-api/admin/operations/console'
const sessionPath = '/app-api/account/session'
const deniedMessage = 'You do not have access to that page.'
/** Held by every journey that queues a seed or pricing refresh: each is one live job per server. */
const adminJobsLock = 'admin-jobs'

function accounts(path: string): string {
  return new URL(path, server('accounts')).href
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

/** The job id an enqueue outcome names. */
async function outcomeJobId(page: Page): Promise<string> {
  const id = /#(\d+)/u.exec((await page.getByTestId('admin-outcome').textContent()) ?? '')?.[1]
  expect(id, 'the job id in the outcome').toBeDefined()
  return id ?? ''
}

/** Cancels a queued job from its detail page, confirming in the dialog. */
async function cancelFromJobPage(page: Page, id: string): Promise<void> {
  await page.goto(accounts(`/admin/jobs/${id}`))
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(new RegExp(`Job #${id}$`, 'u'))
  await page.getByRole('button', { name: 'Cancel Job' }).click()
  await page.getByRole('dialog', { name: 'Cancel This Job?' }).getByRole('button', { name: 'Cancel Job' }).click()
  await expect(page.getByTestId('admin-outcome')).toHaveText(new RegExp(`^Cancelled .+ job #${id} before it started\\.$`, 'u'))
}

test.describe('operator console, administrator', () => {
  test.use({ catalogServer: 'accounts', catalogAccount: 'administrator' })

  test('the header links to the console, a seed refresh queues and stays queued, and a confirmed cancel ends it', async ({
    page,
  }) =>
    withLock(adminJobsLock, async () => {
      await page.goto(accounts('/'))
      await (await openAccountMenu(page)).getByRole('link', { name: 'Admin', exact: true }).click()
      await expect(page).toHaveURL(accounts('/admin'))
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Operator Console')
      await expect(page.getByRole('heading', { level: 2, name: 'Cross-Domain Summaries' })).toBeVisible()
      await expectNoClientSecrets(page, 'signed-in')

      await page.getByRole('button', { name: 'Queue Seed Refresh' }).click()
      await expect(page.getByTestId('admin-outcome')).toHaveText(
        /^(Queued seed refresh job #\d+\.|Seed refresh job #\d+ is already queued or running\.)$/u,
      )
      const id = await outcomeJobId(page)

      // The console reads again: the job is listed, queued, because no worker runs it.
      const row = page.getByRole('list', { name: 'Recent card data jobs' }).locator(`[data-job-id="${id}"]`)
      await expect(row).toContainText('Queued')
      await row.getByRole('link', { name: `Inspect Job #${id}`, exact: true }).click()

      await expect(page).toHaveURL(accounts(`/admin/jobs/${id}`))
      await expect(page.getByRole('heading', { level: 1 })).toHaveText(new RegExp(`^Seed refresh Job #${id}$`, 'u'))
      const state = page.locator('dt', { hasText: 'State' }).locator('xpath=following-sibling::dd[1]')
      await expect(state).toHaveText('Queued')
      await expectAxeClean(page)

      const cancel = page.getByRole('button', { name: 'Cancel Job' })
      await cancel.click()
      const dialog = page.getByRole('dialog', { name: 'Cancel This Job?' })
      await expect(dialog).toContainText(`job #${id} before it runs?`)
      await dialog.getByRole('button', { name: 'Cancel Job' }).click()

      await expect(page.getByTestId('admin-outcome')).toHaveText(`Cancelled Seed refresh job #${id} before it started.`)
      await expect(state).toHaveText('Cancelled')
      await expect(page.getByRole('button', { name: 'Cancel Job' })).toHaveCount(0)
    }),
  )

  test('declining a cancel sends nothing and returns focus to the control', async ({ page }) =>
    withLock(adminJobsLock, async () => {
      await page.goto(accounts('/admin'))
      await page.getByRole('button', { name: 'Queue Seed Refresh' }).click()
      await expect(page.getByTestId('admin-outcome')).toHaveText(/seed refresh job #\d+/iu)
      const id = await outcomeJobId(page)

      const cancels: Request[] = []
      page.on('request', (request) => {
        if (new URL(request.url()).pathname.endsWith('/cancel')) {
          cancels.push(request)
        }
      })
      const opener = page.getByRole('button', { name: `Cancel Job #${id}`, exact: true })
      await opener.click()
      const dialog = page.getByRole('dialog', { name: 'Cancel This Job?' })
      await expect(dialog).toBeVisible()
      await page.keyboard.press('Escape')
      await expect(dialog).toBeHidden()
      await expect(opener).toBeFocused()
      expect(cancels).toEqual([])

      await cancelFromJobPage(page, id)
    }),
  )

  test('a pricing refresh queues on a ready catalog', async ({ page }) =>
    withLock(adminJobsLock, async () => {
      await page.goto(accounts('/admin'))
      await page.getByRole('button', { name: 'Queue Pricing Refresh' }).click()
      await expect(page.getByTestId('admin-outcome')).toHaveText(
        /^(Queued pricing refresh job #\d+\.|Pricing refresh job #\d+ is already queued or running\.)$/u,
      )
      const id = await outcomeJobId(page)
      await expect(page.getByRole('list', { name: 'Recent pricing jobs' }).locator(`[data-job-id="${id}"]`)).toContainText('Queued')

      await cancelFromJobPage(page, id)
    }),
  )

  test('a 403 from an admin call drops the Admin link and leaves the console with the denial announced', async ({
    page,
  }) => {
    // The administrator role is withdrawn mid-session: the next console read answers 403, and
    // the session status read after it no longer names an administrator.
    const forbidden = JSON.stringify({
      ...(await realProblem(page.request, accounts('/app-api/nope'), 404)),
      status: 403,
      title: 'You do not have access to this resource.',
      type: 'urn:grimoire:problem:forbidden',
    })
    let withdrawn = false
    await page.goto(accounts('/admin'))
    await expect(page.getByRole('heading', { level: 2, name: 'Cross-Domain Summaries' })).toBeVisible()
    await expectAdminLink(page, true)

    await page.route(
      (url) => url.pathname === consolePath,
      (route) => {
        withdrawn = true
        return route.fulfill({ status: 403, contentType: 'application/problem+json', body: forbidden })
      },
    )
    await page.route(
      (url) => url.pathname === sessionPath,
      async (route) => {
        if (!withdrawn || route.request().method() !== 'GET') {
          return route.fallback()
        }
        const response = await route.fetch()
        const body = (await response.json()) as Record<string, unknown>
        return route.fulfill({ response, body: JSON.stringify({ ...body, isAdministrator: false }) })
      },
    )

    await page.getByRole('button', { name: 'Reload Console' }).click()

    await expect(page).toHaveURL(accounts('/'))
    await expect(page.getByTestId('app-announcer')).toHaveText(deniedMessage)
    await expectSignedIn(page)
    await expectAdminLink(page, false)
    await expectStayingNotice(page, deniedMessage)
  })
})

test.describe('operator console, member', () => {
  test.use({ catalogServer: 'available' })

  test('a signed-in member is sent home from both admin routes, and sees no Admin link', async ({ page }) => {
    for (const path of ['/admin', '/admin/jobs/42']) {
      await page.goto(new URL(path, server('available')).href)
      await expect(page).toHaveURL(new URL('/', server('available')).href)
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Build from the cards you own.')
      await expect(page.getByTestId('app-announcer')).toHaveText(deniedMessage)
      await expect(noticeStack(page)).toContainText(deniedMessage)
      await expectAdminLink(page, false)
    }
  })
})

test.describe('operator console, anonymous', { tag: '@not_ready' }, () => {
  test('an anonymous visitor goes to sign-in with the job path kept', async ({ page }) => {
    await page.goto(new URL('/admin/jobs/42', server('not_ready')).href)
    await expect(page).toHaveURL(/\/users\/log-in\?/u)
    const query = new URL(page.url()).searchParams
    expect(query.get('returnUrl')).toBe('/admin/jobs/42')
    expect(query.get('reason')).toBe('sign-in-required')
    // A signed-out visitor has no account menu to open.
    await expectSignedOut(page)
    await expect(page.getByRole('link', { name: 'Admin', exact: true })).toHaveCount(0)
  })
})
