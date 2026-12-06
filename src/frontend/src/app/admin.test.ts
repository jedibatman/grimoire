import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import type { AdminConsole } from '@/api'
import { forgetAntiforgeryToken } from '@/api'
import { notices } from '@/shared/notices'

import { adminConsole, cardData, jobSummary, pricingJob, pricingSection } from './adminFixtures'
import AppShell from './AppShell.vue'
import { menuNav } from './features'
import { createAppRouter } from './router'
import { loadRouteViews } from './routeViews'
import { homeReadHandlers, openAccountMenu } from './shellTesting'

const sessionUrl = '/app-api/account/session'
const consoleUrl = '/app-api/admin/operations/console'
/** The usage section's own read, answered empty and kept out of `adminRequests`; its own tests live with the feature. */
const usageUrl = '/app-api/admin/analytics/usage'
const emptySource = { status: 'ok', count: 0, distinctUsers: 0, latestAt: null, recent: [] }
const emptyUsage = {
  productEvents: emptySource,
  analyticsSnapshots: { ...emptySource, captureRetries: { waiting: 0, abandoned: 0 } },
  recentActivity: [],
}
const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const traceId = '00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01'
const deniedMessage = 'You do not have access to that page.'

type Who = 'administrator' | 'member' | 'anonymous'

let who: Who = 'administrator'
/** The signed-in user's id, so a test can switch users. */
let signedInUserId = userId
let sessionReads = 0
/** Every admin request, as `METHOD path body`. */
let adminRequests: string[] = []
/** Usage reads, answered with an empty body and kept apart from the console's exact request lists. */
let usageReads = 0

function sessionBody(current: Who) {
  return current === 'anonymous'
    ? { authenticated: false, isAdministrator: false, providers: [] }
    : {
        authenticated: true,
        userId: signedInUserId,
        email: 'operator@example.test',
        recentAuthenticationExpiresAt: null,
        isAdministrator: current === 'administrator',
        providers: [],
      }
}

const server = setupServer(
  http.get(sessionUrl, () => {
    sessionReads += 1
    return HttpResponse.json(sessionBody(who))
  }),
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  http.get(usageUrl, () => HttpResponse.json(emptyUsage)),
  ...homeReadHandlers(),
)
const histories: RouterHistory[] = []

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['admin', 'admin-job', 'home', 'log-in'])
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
afterEach(() => {
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  forgetAntiforgeryToken()
  who = 'administrator'
  signedInUserId = userId
  sessionReads = 0
  adminRequests = []
  usageReads = 0
})
afterAll(() => server.close())

function problem(status: number, type: string, extra: Record<string, unknown> = {}) {
  return HttpResponse.json(
    { type, title: 'Problem', status, traceId, ...extra },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

/** Serves every admin route; `respond` answers by `METHOD path`, or falls through to a 500. */
function serveAdmin(respond: (endpoint: string, body: string) => Response | undefined) {
  server.use(
    http.all('/app-api/admin/*', async ({ request }) => {
      const path = new URL(request.url).pathname
      const body = await request.text()
      const endpoint = `${request.method} ${path}`
      if (endpoint === `GET ${usageUrl}`) {
        usageReads += 1
        return HttpResponse.json(emptyUsage)
      }
      adminRequests.push(body === '' ? endpoint : `${endpoint} ${body}`)
      return respond(endpoint, body) ?? problem(500, 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1')
    }),
  )
}

function serveConsole(read: () => AdminConsole | Response = () => adminConsole()) {
  serveAdmin((endpoint) => {
    if (endpoint === `POST ${consoleUrl}`) {
      const result = read()
      return result instanceof Response ? result : HttpResponse.json(result)
    }
    return undefined
  })
}

function consoleReads(): number {
  return adminRequests.filter((request) => request === `POST ${consoleUrl}`).length
}

async function renderApp(path: string) {
  window.history.replaceState(null, '', path)
  const history = createWebHistory('/')
  histories.push(history)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createAppRouter(history, queryClient)
  render(AppShell, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]] } })
  await router.isReady()
  return router
}

function currentUrl() {
  return decodeURIComponent(`${window.location.pathname}${window.location.search}`)
}

function announcer() {
  return screen.getByTestId('app-announcer')
}

/** The notice with this text shows in the Notices region, with this tone, and leaves by itself or stays. */
async function expectNotice(text: string, tone: 'success' | 'failure', leaves: 'timed' | 'stays'): Promise<void> {
  await waitFor(() => expect(notices.value.find((notice) => notice.text === text)).toMatchObject({ tone, timed: leaves === 'timed' }))
  const shown = await within(await screen.findByRole('region', { name: 'Notices' })).findByText(text)
  expect(shown.closest('[data-tone]')?.getAttribute('data-tone')).toBe(tone)
}

/**
 * The open account menu's link names. A closed menu renders no item, so an assertion that Admin is
 * absent reads the open menu and checks that Settings is there.
 */
async function menuLinks(): Promise<(string | undefined)[]> {
  return within(await openAccountMenu())
    .getAllByRole('link')
    .map((item) => item.textContent?.trim())
}

async function expectNoAdminLink(): Promise<void> {
  const links = await menuLinks()
  expect(links).toContain('Settings')
  expect(links).not.toContain('Admin')
}

/** Waits for the console sections. Text queries, because role queries over the whole console are slow in jsdom. */
async function consoleReady() {
  await screen.findByText('Cross-Domain Summaries', {}, { timeout: 3000 })
}

async function confirmIn(name: string) {
  const dialog = await screen.findByRole('dialog')
  await fireEvent.click(within(dialog).getByRole('button', { name }))
}

describe('administrator routing', () => {
  it('shows the Admin link only to administrators', async () => {
    serveConsole()
    await renderApp('/')
    const link = within(await openAccountMenu()).getByRole('link', { name: 'Admin' })
    expect(link.getAttribute('href')).toBe('/admin')
    // Every account menu item an administrator sees, by order, the shell's API Docs link among
    // them; derived from the manifests so a new feature's entry needs no edit here.
    const rendered = await menuLinks()
    expect(rendered).toEqual(menuNav.map((item) => (item.kind === 'route' ? item.entry.label : item.link.label)))
    // Admin between API Docs and Settings.
    expect(rendered.indexOf('API Docs')).toBeLessThan(rendered.indexOf('Admin'))
    expect(rendered.indexOf('Admin')).toBe(rendered.indexOf('Settings') - 1)
    cleanup()

    who = 'member'
    await renderApp('/')
    await expectNoAdminLink()
    cleanup()

    who = 'anonymous'
    await renderApp('/')
    // Shown only once the session status says no one is signed in; the header's Sign In shows before that.
    await screen.findByRole('link', { name: 'Access Your Account' })
    // A signed-out visitor has no account menu to open.
    expect(screen.queryByRole('button', { name: 'Account' })).toBeNull()
    expect(screen.queryByRole('link', { name: 'Admin' })).toBeNull()
  })

  it.each(['/admin', '/admin/jobs/42'])('sends a signed-in non-administrator from %s home with the denial, and no admin request', async (path) => {
    who = 'member'
    serveConsole()
    await renderApp(path)

    await waitFor(() => expect(announcer().textContent).toBe(deniedMessage))
    await expectNotice(deniedMessage, 'failure', 'stays')
    expect(currentUrl()).toBe('/')
    expect(screen.getByRole('heading', { level: 1 }).textContent?.trim()).toBe('Home')
    expect(adminRequests).toEqual([])
    expect(usageReads).toBe(0)
  })

  it('sends an anonymous visitor to sign-in with the job path kept', async () => {
    who = 'anonymous'
    serveConsole()
    await renderApp('/admin/jobs/42')

    await waitFor(() => expect(window.location.pathname).toBe('/users/log-in'))
    const query = new URLSearchParams(window.location.search)
    expect(query.get('returnUrl')).toBe('/admin/jobs/42')
    expect(query.get('reason')).toBe('sign-in-required')
    expect(adminRequests).toEqual([])
    expect(usageReads).toBe(0)
  })

  it('on a focus recheck that finds the same user no longer an administrator, leaves the console with the denial', async () => {
    serveConsole()
    await renderApp('/admin')
    await consoleReady()

    who = 'member'
    window.dispatchEvent(new Event('focus'))

    await waitFor(() => expect(currentUrl()).toBe('/'))
    await waitFor(() => expect(announcer().textContent).toBe(deniedMessage))
    await expectNotice(deniedMessage, 'failure', 'stays')
    await expectNoAdminLink()
    expect(consoleReads()).toBe(1)
  })

  it('on a switch to a non-administrator user, leaves the console rather than remount it', async () => {
    serveConsole()
    await renderApp('/admin')
    await consoleReady()

    who = 'member'
    signedInUserId = '9b2c4d6e-8f0a-4b1c-9d2e-3f4a5b6c7d8e'
    window.dispatchEvent(new Event('focus'))

    await waitFor(() => expect(currentUrl()).toBe('/'))
    await waitFor(() =>
      expect(announcer().textContent).toBe('The signed-in account changed in another tab. This page now shows the current account.'),
    )
    await expectNotice('The signed-in account changed in another tab. This page now shows the current account.', 'success', 'stays')
    expect(screen.queryByText('Cross-Domain Summaries')).toBeNull()
    expect(consoleReads()).toBe(1)
  })

  it('opens the console from the header link', async () => {
    serveConsole()
    const router = await renderApp('/')
    await fireEvent.click(within(await openAccountMenu()).getByRole('link', { name: 'Admin' }))

    await consoleReady()
    expect(router.currentRoute.value.name).toBe('admin')
    expect(document.title).toBe('Operator Console · Grimoire')
  })
})

describe('operator console', () => {
  it('shows a loading state, then every section from one console read', async () => {
    let release: (() => void) | undefined
    server.use(
      http.post(consoleUrl, async () => {
        adminRequests.push(`POST ${consoleUrl}`)
        await new Promise<void>((resolve) => {
          release = resolve
        })
        return HttpResponse.json(adminConsole())
      }),
    )
    await renderApp('/admin')

    await waitFor(() => expect(screen.getByText('Loading the operator console…')).toBeTruthy())
    await waitFor(() => expect(release).toBeDefined())
    release?.()

    await consoleReady()
    expect(screen.getByRole('heading', { level: 2, name: 'Cross-Domain Summaries' })).toBeTruthy()
    expect(screen.queryByText('Loading the operator console…')).toBeNull()
    expect(screen.getByRole('heading', { level: 2, name: 'Price Freshness' })).toBeTruthy()
    expect(screen.getByRole('heading', { level: 2, name: 'Catalog Refresh Jobs' })).toBeTruthy()
    // Refresh health: queue and failure copy, and the hidden-failure count.
    expect(screen.getByText('1 queued')).toBeTruthy()
    expect(screen.getByText('3 open failures need operator attention.')).toBeTruthy()
    expect(screen.getByText('+ 2 more open failures not shown.')).toBeTruthy()
    expect(
      screen.getByText('Latest successful pricing refresh completed 2026-11-19 04:00:00Z using source data updated 2026-11-19 03:00:00Z.'),
    ).toBeTruthy()
    // The schedules show as their cron expressions.
    expect(screen.getByText('0 5 * * *')).toBeTruthy()
    expect(screen.getByText('0 4 * * 0')).toBeTruthy()
    // Smart-signal evidence.
    expect(screen.getByText('No upstream change since the last snapshot.')).toBeTruthy()
    expect(screen.getByText('Updated 2026-11-21 06:00:00Z • 2048 bytes')).toBeTruthy()
    // Jobs carry their eligible actions only.
    const cardJobs = screen.getByRole('list', { name: 'Recent card data jobs' })
    expect(within(cardJobs).getByRole('button', { name: 'Cancel Job #12' })).toBeTruthy()
    expect(within(cardJobs).queryByRole('button', { name: 'Retry Job #12' })).toBeNull()
    expect(within(cardJobs).getByRole('link', { name: 'Inspect Job #12' }).getAttribute('href')).toBe('/admin/jobs/12')
    const pricingJobs = screen.getByRole('list', { name: 'Recent pricing jobs' })
    expect(within(pricingJobs).getByRole('button', { name: 'Retry Job #30' })).toBeTruthy()
    expect(within(pricingJobs).getByText('0 updated • 0 matched • 0 missing')).toBeTruthy()
    // The console read carries no product access or usage: those sections read on their own.
    for (const section of ['admin-section-refresh-health', 'admin-section-pricing', 'admin-section-card-data']) {
      expect(screen.getByTestId(section).textContent).not.toMatch(/product access|usage|analytics/i)
    }
    expect(consoleReads()).toBe(1)
  })

  it('renders a degraded section on its own while the others render', async () => {
    serveConsole(() => adminConsole({ cardData: { value: null, degraded: true } }))
    await renderApp('/admin')

    await screen.findByText(
      /Catalog refresh status could not be loaded\. Retry the page or inspect the server logs before trusting the broader-catalog controls\./,
    )
    expect(screen.getByRole('heading', { level: 2, name: 'Price Freshness' })).toBeTruthy()
    expect(screen.getByRole('list', { name: 'Recent pricing jobs' })).toBeTruthy()
    expect(screen.getByText('3 open failures need operator attention.')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Queue Seed Refresh' })).toBeNull()
  })

  it('renders degraded refresh health on its own, directing the operator to retry or inspect the logs', async () => {
    serveConsole(() => adminConsole({ refreshHealth: { value: null, degraded: true } }))
    await renderApp('/admin')

    await screen.findByText(
      /Cross-domain refresh health could not be loaded\. Retry the page or inspect the server logs before trusting refresh status\./,
    )
    expect(screen.queryByText('3 open failures need operator attention.')).toBeNull()
    expect(screen.getByRole('list', { name: 'Recent card data jobs' })).toBeTruthy()
    expect(screen.getByRole('list', { name: 'Recent pricing jobs' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Queue Seed Refresh' })).toBeTruthy()
  })

  it('degrades only the smart-signal evidence when it did not load in time', async () => {
    serveConsole(() =>
      adminConsole({ cardData: { value: cardData({ signalEvidence: { recentEvaluations: [], degraded: true } }), degraded: false } }),
    )
    await renderApp('/admin')

    await screen.findByText(/Smart-signal evidence could not be loaded\./)
    expect(screen.getByRole('button', { name: 'Queue Seed Refresh' })).toBeTruthy()
    expect(screen.getByRole('list', { name: 'Recent card data jobs' })).toBeTruthy()
  })

  it('offers a retry for an unexpected console failure', async () => {
    let fail = true
    serveConsole(() => (fail ? problem(500, 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1') : adminConsole()))
    await renderApp('/admin')

    await screen.findByRole('heading', { level: 2, name: 'Console Request Failed' })
    expect(screen.getByText(traceId)).toBeTruthy()
    fail = false
    await fireEvent.click(screen.getByRole('button', { name: 'Retry' }))
    await consoleReady()
  })

  it('shows the failed state for a 401 while the session still reads signed in', async () => {
    let unauthenticated = true
    serveConsole(() => (unauthenticated ? problem(401, 'urn:grimoire:problem:unauthenticated') : adminConsole()))
    await renderApp('/admin')

    await screen.findByRole('heading', { level: 2, name: 'Console Request Failed' })
    expect(currentUrl()).toBe('/admin')
    unauthenticated = false
    await fireEvent.click(screen.getByRole('button', { name: 'Retry' }))
    await consoleReady()
  })

  it('ignores Reload Console while the console is reading, rather than restarting the read', async () => {
    let hold = false
    let release: (() => void) | undefined
    server.use(
      http.post(consoleUrl, async () => {
        adminRequests.push(`POST ${consoleUrl}`)
        if (hold) {
          await new Promise<void>((resolve) => {
            release = resolve
          })
        }
        return HttpResponse.json(adminConsole())
      }),
    )
    await renderApp('/admin')
    await consoleReady()

    hold = true
    const reload = screen.getByRole('button', { name: 'Reload Console' })
    await fireEvent.click(reload)
    await waitFor(() => expect(reload.getAttribute('aria-disabled')).toBe('true'))
    await fireEvent.click(reload)
    await fireEvent.click(reload)
    await waitFor(() => expect(release).toBeDefined())
    expect(consoleReads()).toBe(2)

    release?.()
    await waitFor(() => expect(screen.getByRole('button', { name: 'Reload Console' }).getAttribute('aria-disabled')).toBeNull())
    expect(consoleReads()).toBe(2)
  })

  it('does not re-read on focus: the console keeps its last read', async () => {
    serveConsole()
    await renderApp('/admin')
    await consoleReady()

    window.dispatchEvent(new Event('focus'))
    document.dispatchEvent(new Event('visibilitychange'))
    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(consoleReads()).toBe(1)
  })

  it('on a 403, drops the console, rechecks the session so the Admin link goes, and leaves with the denial', async () => {
    let forbid = false
    serveConsole(() => (forbid ? problem(403, 'urn:grimoire:problem:forbidden') : adminConsole()))
    await renderApp('/admin')
    await consoleReady()
    expect(within(await openAccountMenu()).getByRole('link', { name: 'Admin' })).toBeTruthy()
    const readsBefore = sessionReads

    // The administrator is demoted; the next read is refused.
    forbid = true
    who = 'member'
    await fireEvent.click(screen.getByRole('button', { name: 'Reload Console' }))

    await waitFor(() => expect(currentUrl()).toBe('/'))
    await waitFor(() => expect(announcer().textContent).toBe(deniedMessage))
    await expectNotice(deniedMessage, 'failure', 'stays')
    expect(sessionReads).toBeGreaterThan(readsBefore)
    await expectNoAdminLink()
    expect(screen.queryByText(/Cross-Domain Summaries|Seed refresh/)).toBeNull()
  })
})

describe('console actions', () => {
  it('asks before a retry, sends nothing when declined, and re-reads after a confirmed retry', async () => {
    let retried = false
    serveAdmin((endpoint) => {
      if (endpoint === `POST ${consoleUrl}`) {
        const job = retried ? jobSummary({ state: 'available', stateLabel: 'Queued' }) : jobSummary({ state: 'discarded', stateLabel: 'Discarded' })
        return HttpResponse.json(adminConsole({ cardData: { value: cardData({ recentJobs: [job] }), degraded: false } }))
      }
      if (endpoint === 'POST /app-api/admin/operations/jobs/12/retry') {
        retried = true
        return HttpResponse.json(jobSummary({ state: 'available', stateLabel: 'Queued' }))
      }
      return undefined
    })
    await renderApp('/admin')
    await consoleReady()
    const retry = screen.getByRole('button', { name: 'Retry Job #12' })

    await fireEvent.click(retry)
    const dialog = await screen.findByRole('dialog', { name: 'Retry This Job?' })
    expect(within(dialog).getByText('Retry Seed refresh job #12?')).toBeTruthy()
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Go Back' }))
    expect(adminRequests).toEqual([`POST ${consoleUrl}`])
    expect(document.activeElement).toBe(retry)

    await fireEvent.click(retry)
    await confirmIn('Retry Job')

    await waitFor(() => expect(screen.getByTestId('admin-outcome').textContent?.trim()).toBe('Retried Seed refresh job #12. It is queued again.'))
    await waitFor(() => expect(consoleReads()).toBe(2))
    expect(adminRequests).toContain('POST /app-api/admin/operations/jobs/12/retry')
  })

  it('asks before a cancel, sends nothing when declined, and re-reads after a confirmed cancel', async () => {
    let cancelled = false
    serveAdmin((endpoint) => {
      if (endpoint === `POST ${consoleUrl}`) {
        const job = cancelled ? jobSummary({ state: 'cancelled', stateLabel: 'Cancelled' }) : jobSummary()
        return HttpResponse.json(adminConsole({ cardData: { value: cardData({ recentJobs: [job] }), degraded: false } }))
      }
      if (endpoint === 'POST /app-api/admin/operations/jobs/12/cancel') {
        cancelled = true
        return HttpResponse.json(jobSummary({ state: 'cancelled', stateLabel: 'Cancelled', cancelledAt: '2026-11-21T09:31:00Z' }))
      }
      return undefined
    })
    await renderApp('/admin')
    await consoleReady()
    const cancel = screen.getByRole('button', { name: 'Cancel Job #12' })

    await fireEvent.click(cancel)
    const dialog = await screen.findByRole('dialog', { name: 'Cancel This Job?' })
    expect(within(dialog).getByText('Cancel Seed refresh job #12 before it runs?')).toBeTruthy()
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Go Back' }))
    expect(adminRequests).toEqual([`POST ${consoleUrl}`])
    expect(document.activeElement).toBe(cancel)

    await fireEvent.click(cancel)
    await confirmIn('Cancel Job')

    await waitFor(() => expect(screen.getByTestId('admin-outcome').textContent?.trim()).toBe('Cancelled Seed refresh job #12 before it started.'))
    await waitFor(() => expect(consoleReads()).toBe(2))
    expect(adminRequests).toContain('POST /app-api/admin/operations/jobs/12/cancel')
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Cancel Job #12' })).toBeNull())
  })

  it('announces a job-ineligible answer with the job state, and re-reads', async () => {
    serveAdmin((endpoint) => {
      if (endpoint === `POST ${consoleUrl}`) {
        return HttpResponse.json(adminConsole())
      }
      if (endpoint === 'POST /app-api/admin/operations/jobs/30/retry') {
        return problem(409, 'urn:grimoire:problem:job-ineligible', {
          job: pricingJob({ state: 'available', stateLabel: 'Queued', discardedAt: null }),
        })
      }
      return undefined
    })
    await renderApp('/admin')
    await consoleReady()
    await fireEvent.click(screen.getByRole('button', { name: 'Retry Job #30' }))
    await confirmIn('Retry Job')

    await waitFor(() =>
      expect(screen.getByTestId('admin-alert').textContent?.trim()).toBe(
        'Retry is only available for retryable or discarded jobs. Pricing refresh job #30 is currently queued.',
      ),
    )
    await waitFor(() => expect(consoleReads()).toBe(2))
  })

  it('says a job-ineligible answer without the job did not apply because the state changed, and re-reads', async () => {
    serveAdmin((endpoint) => {
      if (endpoint === `POST ${consoleUrl}`) {
        return HttpResponse.json(adminConsole())
      }
      if (endpoint === 'POST /app-api/admin/operations/jobs/30/retry') {
        return problem(409, 'urn:grimoire:problem:job-ineligible')
      }
      return undefined
    })
    await renderApp('/admin')
    await consoleReady()
    await fireEvent.click(screen.getByRole('button', { name: 'Retry Job #30' }))
    await confirmIn('Retry Job')

    await waitFor(() =>
      expect(screen.getByTestId('admin-alert').textContent?.trim()).toBe('Retry did not apply to job #30; its state changed.'),
    )
    await waitFor(() => expect(consoleReads()).toBe(2))
  })

  it('leaves a changed principal to session handling, never reporting an ineligible job', async () => {
    serveAdmin((endpoint) => {
      if (endpoint === `POST ${consoleUrl}`) {
        return HttpResponse.json(adminConsole())
      }
      if (endpoint === 'POST /app-api/admin/operations/jobs/30/retry') {
        return problem(409, 'urn:grimoire:problem:principal-changed')
      }
      return undefined
    })
    await renderApp('/admin')
    await consoleReady()
    await fireEvent.click(screen.getByRole('button', { name: 'Retry Job #30' }))
    await confirmIn('Retry Job')

    await waitFor(() =>
      expect(announcer().textContent).toBe('Your account changed in another tab, so nothing was saved. Check the page and try again.'),
    )
    await expectNotice('Your account changed in another tab, so nothing was saved. Check the page and try again.', 'failure', 'stays')
    expect(screen.getByTestId('admin-alert').textContent?.trim() ?? '').not.toMatch(/only available/)
  })

  it('shows import field errors beside their fields, announced, with nothing reported as queued', async () => {
    serveAdmin((endpoint) => {
      if (endpoint === `POST ${consoleUrl}`) {
        return HttpResponse.json(adminConsole())
      }
      if (endpoint === 'POST /app-api/admin/catalog/mtg/import') {
        return problem(400, 'urn:grimoire:problem:validation', {
          errors: { fromFile: ['must be a file inside the import directory'], setsFromFile: ['must be a file inside the import directory'] },
        })
      }
      return undefined
    })
    await renderApp('/admin')
    await consoleReady()
    const cards = screen.getByLabelText('Cards snapshot file')
    await fireEvent.update(cards, '  /elsewhere/cards.json  ')
    await fireEvent.update(screen.getByLabelText('Sets file (optional)'), '/elsewhere/sets.json')
    await fireEvent.click(screen.getByRole('button', { name: 'Queue Local Snapshot Import' }))

    await waitFor(() => expect(cards.getAttribute('aria-invalid')).toBe('true'))
    expect(adminRequests).toContain(
      `POST /app-api/admin/catalog/mtg/import ${JSON.stringify({ source: 'snapshot', fromFile: '/elsewhere/cards.json', setsFromFile: '/elsewhere/sets.json', force: false })}`,
    )
    const describedBy = cards.getAttribute('aria-describedby') ?? ''
    expect(document.getElementById(describedBy)?.textContent?.trim()).toBe('must be a file inside the import directory')
    expect(screen.getByLabelText('Sets file (optional)').getAttribute('aria-invalid')).toBe('true')
    await waitFor(() =>
      expect(screen.getByTestId('admin-alert').textContent?.trim()).toBe(
        'Local snapshot import could not be queued. Fix the highlighted file-path errors and try again.',
      ),
    )
    expect(screen.getByTestId('admin-outcome').textContent?.trim()).toBe('')
    expect(document.activeElement).toBe(cards)
  })

  it('shows a 413 as file paths that are too long, beside the cards field', async () => {
    serveAdmin((endpoint) => {
      if (endpoint === `POST ${consoleUrl}`) {
        return HttpResponse.json(adminConsole())
      }
      if (endpoint === 'POST /app-api/admin/catalog/mtg/import') {
        return problem(413, 'urn:grimoire:problem:payload-too-large')
      }
      return undefined
    })
    await renderApp('/admin')
    await consoleReady()
    const cards = screen.getByLabelText('Cards snapshot file')
    await fireEvent.update(cards, `/imports/${'a'.repeat(200)}.json`)
    await fireEvent.click(screen.getByRole('button', { name: 'Queue Local Snapshot Import' }))

    await waitFor(() => expect(cards.getAttribute('aria-invalid')).toBe('true'))
    expect(document.getElementById(cards.getAttribute('aria-describedby') ?? '')?.textContent?.trim()).toBe(
      'The file paths are too long.',
    )
    await waitFor(() =>
      expect(screen.getByTestId('admin-alert').textContent?.trim()).toBe(
        'Local snapshot import could not be queued. Fix the highlighted file-path errors and try again.',
      ),
    )
    expect(document.body.textContent).not.toContain('could not be queued right now')
    expect(document.activeElement).toBe(cards)
  })

  it('moves focus to the submit button for a source error alone, which describes it', async () => {
    serveAdmin((endpoint) => {
      if (endpoint === `POST ${consoleUrl}`) {
        return HttpResponse.json(adminConsole())
      }
      if (endpoint === 'POST /app-api/admin/catalog/mtg/import') {
        return problem(400, 'urn:grimoire:problem:validation', { errors: { sourceKind: ['is invalid'] } })
      }
      return undefined
    })
    await renderApp('/admin')
    await consoleReady()
    await fireEvent.update(screen.getByLabelText('Cards snapshot file'), '/imports/cards.json')
    const submit = screen.getByRole('button', { name: 'Queue Local Snapshot Import' })
    await fireEvent.click(submit)

    await waitFor(() => expect(document.activeElement).toBe(submit))
    expect(document.getElementById(submit.getAttribute('aria-describedby') ?? '')?.textContent?.trim()).toBe('is invalid')
    expect(screen.getByLabelText('Cards snapshot file').getAttribute('aria-invalid')).toBeNull()
  })

  it('refuses a blank cards path without a request', async () => {
    serveConsole()
    await renderApp('/admin')
    await consoleReady()
    await fireEvent.click(screen.getByRole('button', { name: 'Queue Local Snapshot Import' }))

    await waitFor(() => expect(screen.getByLabelText('Cards snapshot file').getAttribute('aria-invalid')).toBe('true'))
    expect(screen.getByText("can't be blank")).toBeTruthy()
    expect(adminRequests).toEqual([`POST ${consoleUrl}`])
  })

  it('queues seed and snapshot refreshes, announcing a reused job', async () => {
    serveAdmin((endpoint, body) => {
      if (endpoint === `POST ${consoleUrl}`) {
        return HttpResponse.json(adminConsole())
      }
      if (endpoint === 'POST /app-api/admin/catalog/mtg/import') {
        const source = (JSON.parse(body) as { source: string }).source
        return source === 'seed'
          ? HttpResponse.json(jobSummary({ id: 41 }), { status: 202 })
          : HttpResponse.json(jobSummary({ id: 42, operationLabel: 'Snapshot refresh', sourceKind: 'snapshot', conflict: true }), { status: 202 })
      }
      return undefined
    })
    await renderApp('/admin')
    await consoleReady()
    await fireEvent.click(screen.getByRole('button', { name: 'Queue Seed Refresh' }))
    await waitFor(() => expect(screen.getByTestId('admin-outcome').textContent?.trim()).toBe('Queued seed refresh job #41.'))
    const snapshot = screen.getByRole('button', { name: 'Queue Snapshot Refresh' })
    await waitFor(() => expect(snapshot.getAttribute('aria-disabled')).toBeNull())
    expect(consoleReads()).toBe(2)

    await fireEvent.click(snapshot)
    await waitFor(() =>
      expect(screen.getByTestId('admin-outcome').textContent?.trim()).toBe('Snapshot refresh job #42 is already queued or running.'),
    )
    expect(adminRequests.filter((request) => request.startsWith('POST /app-api/admin/catalog/mtg/import'))).toEqual([
      `POST /app-api/admin/catalog/mtg/import ${JSON.stringify({ source: 'seed', force: false })}`,
      `POST /app-api/admin/catalog/mtg/import ${JSON.stringify({ source: 'snapshot', force: false })}`,
    ])
  })

  it('reports catalog-not-ready on the pricing enqueue by its type', async () => {
    serveAdmin((endpoint) => {
      if (endpoint === `POST ${consoleUrl}`) {
        return HttpResponse.json(adminConsole())
      }
      if (endpoint === 'POST /app-api/admin/catalog/mtg/pricing-refresh') {
        return problem(409, 'urn:grimoire:problem:catalog-not-ready')
      }
      return undefined
    })
    await renderApp('/admin')
    await consoleReady()
    await fireEvent.click(screen.getByRole('button', { name: 'Queue Pricing Refresh' }))

    await waitFor(() =>
      expect(screen.getByTestId('admin-alert').textContent?.trim()).toBe('Complete a catalog refresh before queuing pricing-only work.'),
    )
  })

  it('holds the pricing enqueue while the catalog is not ready', async () => {
    serveConsole(() => adminConsole({ pricing: { value: pricingSection({ catalogReady: false }), degraded: false } }))
    await renderApp('/admin')
    await consoleReady()
    const queue = screen.getByRole('button', { name: 'Queue Pricing Refresh' })
    expect(queue.getAttribute('aria-disabled')).toBe('true')
    await fireEvent.click(queue)
    expect(adminRequests).toEqual([`POST ${consoleUrl}`])
  })
})

describe('job detail', () => {
  const jobUrl = '/app-api/admin/operations/jobs/30'

  it('renders a job with its lifecycle, linked audit, and failure details', async () => {
    serveAdmin((endpoint) => (endpoint === `GET ${jobUrl}` ? HttpResponse.json(pricingJob()) : undefined))
    await renderApp('/admin/jobs/30')

    await screen.findByRole('heading', { level: 1, name: 'Pricing refresh Job #30' })
    expect(screen.getByRole('heading', { level: 2, name: 'Linked Pricing Refresh' })).toBeTruthy()
    expect(screen.getByText(/No linked pricing refresh row exists yet\./)).toBeTruthy()
    expect(screen.getByRole('heading', { level: 3, name: 'Job execution failure' })).toBeTruthy()
    expect(screen.getByText('upstream timed out')).toBeTruthy()
    expect(screen.getByText('2026-11-20 08:00:00Z')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Retry Job' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Cancel Job' })).toBeNull()
  })

  it('renders a malformed identifier as not found, in place, with no request', async () => {
    serveAdmin(() => undefined)
    await renderApp('/admin/jobs/not-a-job')

    await screen.findByRole('heading', { level: 2, name: 'Job Not Found' })
    expect(screen.getByRole('link', { name: 'Return To Operator Console' }).getAttribute('href')).toBe('/admin')
    expect(adminRequests).toEqual([])
    expect(usageReads).toBe(0)
  })

  it('renders a job-not-found answer as not found, in place', async () => {
    serveAdmin((endpoint) => (endpoint === 'GET /app-api/admin/operations/jobs/99' ? problem(404, 'urn:grimoire:problem:job-not-found') : undefined))
    await renderApp('/admin/jobs/99')

    await screen.findByRole('heading', { level: 2, name: 'Job Not Found' })
    expect(currentUrl()).toBe('/admin/jobs/99')
    expect(screen.getByRole('link', { name: 'Return To Operator Console' }).getAttribute('href')).toBe('/admin')
  })

  it('offers a retry for an unexpected job failure', async () => {
    let fail = true
    serveAdmin((endpoint) =>
      endpoint === `GET ${jobUrl}` ? (fail ? problem(500, 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1') : HttpResponse.json(pricingJob())) : undefined,
    )
    await renderApp('/admin/jobs/30')

    await screen.findByRole('heading', { level: 2, name: 'Job Request Failed' })
    fail = false
    await fireEvent.click(screen.getByRole('button', { name: 'Retry' }))
    await screen.findByRole('heading', { level: 1, name: 'Pricing refresh Job #30' })
  })

  it('confirms a retry, announces it, and re-reads the job', async () => {
    let retried = false
    serveAdmin((endpoint) => {
      if (endpoint === `GET ${jobUrl}`) {
        return HttpResponse.json(retried ? pricingJob({ state: 'available', stateLabel: 'Queued', maxAttempts: 6 }) : pricingJob())
      }
      if (endpoint === `POST ${jobUrl}/retry`) {
        retried = true
        return HttpResponse.json(pricingJob({ state: 'available', stateLabel: 'Queued', maxAttempts: 6 }))
      }
      return undefined
    })
    await renderApp('/admin/jobs/30')
    await fireEvent.click(await screen.findByRole('button', { name: 'Retry Job' }))
    const dialog = await screen.findByRole('dialog', { name: 'Retry This Job?' })
    expect(within(dialog).getByText('Retry Pricing refresh job #30?')).toBeTruthy()
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Retry Job' }))

    await waitFor(() => expect(screen.getByTestId('admin-outcome').textContent?.trim()).toBe('Retried Pricing refresh job #30. It is queued again.'))
    await waitFor(() => expect(screen.getByText('5/6')).toBeTruthy())
    expect(adminRequests.filter((request) => request === `GET ${jobUrl}`)).toHaveLength(2)
  })

  it('on a 403, leaves the job view with the denial', async () => {
    serveAdmin((endpoint) => (endpoint === `GET ${jobUrl}` ? problem(403, 'urn:grimoire:problem:forbidden') : undefined))
    await renderApp('/admin/jobs/30')

    await waitFor(() => expect(currentUrl()).toBe('/'))
    await waitFor(() => expect(announcer().textContent).toBe(deniedMessage))
    await expectNotice(deniedMessage, 'failure', 'stays')
  })
})
