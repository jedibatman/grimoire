import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import { forgetAntiforgeryToken, type AdminUsage } from '@/api'
import { adminConsole } from '@/app/adminFixtures'
import AppShell from '@/app/AppShell.vue'
import { createAppRouter } from '@/app/router'
import { loadRouteViews } from '@/app/routeViews'
import { homeReadHandlers, openAccountMenu } from '@/app/shellTesting'
import { notices } from '@/shared/notices'

import { accessSubject, adminUsage, failedEvents, failedSnapshots, productEvent, subjectId } from './analyticsFixtures'

// The console's product-access and usage sections, in the whole app at `/admin`: each section
// reads through its own request, apart from the console read.

const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const operatorEmail = 'operator@example.test'
const sessionUrl = '/app-api/account/session'
const consoleUrl = '/app-api/admin/operations/console'
const usageUrl = '/app-api/admin/analytics/usage'
const lookupUrl = '/app-api/admin/product-access/lookup'
const updateUrl = (id: string) => `/app-api/admin/product-access/users/${id}`
const traceId = '00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01'
const deniedMessage = 'You do not have access to that page.'

let isAdministrator = true
let sessionReads = 0
/** Every admin request, as `METHOD path body`. */
let adminRequests: string[] = []

function sessionBody() {
  return {
    authenticated: true,
    userId,
    email: operatorEmail,
    recentAuthenticationExpiresAt: null,
    isAdministrator,
    hasAnalyticsCapability: false,
    providers: [],
  }
}

const server = setupServer(
  http.get(sessionUrl, () => {
    sessionReads += 1
    return HttpResponse.json(sessionBody())
  }),
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  ...homeReadHandlers(),
)
const histories: RouterHistory[] = []

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['admin', 'home'])
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
afterEach(() => {
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  forgetAntiforgeryToken()
  isAdministrator = true
  sessionReads = 0
  adminRequests = []
})
afterAll(() => server.close())

function problem(status: number, type: string, extra: Record<string, unknown> = {}) {
  return HttpResponse.json(
    { type, title: 'Problem', status, traceId, ...extra },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

function validation(errors: Record<string, string[]>) {
  return problem(400, 'urn:grimoire:problem:validation', { errors })
}

type Respond = (endpoint: string, body: string) => Response | Promise<Response> | undefined

/**
 * Serves every admin route: the console and usage reads from `console` and `usage`, and anything
 * else from `respond`, or a 500.
 */
function serveAdmin({
  usage = () => HttpResponse.json(adminUsage()),
  console: consoleRead = () => HttpResponse.json(adminConsole()),
  respond = () => undefined,
}: { usage?: () => Response | Promise<Response>; console?: () => Response; respond?: Respond } = {}) {
  server.use(
    http.all('/app-api/admin/*', async ({ request }) => {
      const path = new URL(request.url).pathname
      const body = await request.text()
      const endpoint = `${request.method} ${path}`
      adminRequests.push(body === '' ? endpoint : `${endpoint} ${body}`)
      if (endpoint === `GET ${usageUrl}`) {
        return usage()
      }
      if (endpoint === `POST ${consoleUrl}`) {
        return consoleRead()
      }
      return (await respond(endpoint, body)) ?? problem(500, 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1')
    }),
  )
}

function usageBody(change: (usage: AdminUsage) => AdminUsage = (usage) => usage) {
  return () => HttpResponse.json(change(adminUsage()))
}

async function renderApp(path = '/admin') {
  window.history.replaceState(null, '', path)
  const history = createWebHistory('/')
  histories.push(history)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createAppRouter(history, queryClient)
  render(AppShell, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]] } })
  await router.isReady()
  return router
}

function requestsTo(endpoint: string): string[] {
  return adminRequests.filter((request) => request.startsWith(endpoint))
}

function announcer() {
  return screen.getByTestId('app-announcer')
}

function productAccess() {
  return screen.getByTestId('admin-section-product-access')
}

function usageSection() {
  return screen.getByTestId('admin-section-usage')
}

async function lookUp(email: string) {
  const input = await screen.findByLabelText('User email')
  await fireEvent.update(input, email)
  await fireEvent.click(within(productAccess()).getByRole('button', { name: 'Load Product Access' }))
}

async function loadedSubject() {
  return within(productAccess()).findByTestId('admin-product-access-subject', {}, { timeout: 3000 })
}

/** A lookup route answering `subject`, and an update route answering `update`. */
function respondWith(subject = accessSubject(), update?: (body: Record<string, unknown>) => Response): Respond {
  return (endpoint, body) => {
    if (endpoint === `POST ${lookupUrl}`) {
      return HttpResponse.json(subject)
    }
    if (endpoint === `PATCH ${updateUrl(subject.userId)}` && update) {
      return update(JSON.parse(body) as Record<string, unknown>)
    }
    return undefined
  }
}

describe('product access', () => {
  it('starts empty, looks a user up by email in the body, and shows the subject', async () => {
    serveAdmin({ respond: respondWith() })
    await renderApp()

    expect(
      await within(productAccess()).findByText('Load a user to inspect their current tier, capabilities, and internal admin state.'),
    ).toBeTruthy()
    expect(within(productAccess()).getByRole('heading', { level: 2, name: 'Capabilities and Tiers' })).toBeTruthy()

    await lookUp('  COLLECTOR@example.test  ')
    const subject = await loadedSubject()

    // An email input drops surrounding whitespace itself; the server trims and lowercases.
    expect(requestsTo(`POST ${lookupUrl}`)).toEqual([`POST ${lookupUrl} {"email":"COLLECTOR@example.test"}`])
    expect(adminRequests.some((request) => request.includes('?'))).toBe(false)
    await waitFor(() =>
      expect(screen.getByTestId('admin-product-access-outcome').textContent?.trim()).toBe(
        'Loaded product access for collector@example.test.',
      ),
    )
    expect(within(subject).getByRole('heading', { level: 3, name: 'collector@example.test' })).toBeTruthy()
    expect(
      within(subject).getByText(
        'Access set by an operator. There is no billing, plan history, or self-service checkout.',
      ),
    ).toBeTruthy()
    expect(within(subject).getByText('No premium-only capabilities enabled.')).toBeTruthy()
    expect(within(subject).getByText('No internal admin access.')).toBeTruthy()
    expect(within(subject).getByText('Standard user', { selector: 'span' })).toBeTruthy()
    expect((within(subject).getByLabelText('Product tier') as HTMLSelectElement).value).toBe('free')
    expect((within(subject).getByLabelText('Internal admin') as HTMLSelectElement).selectedOptions[0]?.textContent?.trim()).toBe(
      'Standard user',
    )
    // The input now holds the canonical email.
    expect((screen.getByLabelText('User email') as HTMLInputElement).value).toBe('collector@example.test')
    expect(screen.queryByTestId('admin-product-access-empty')).toBeNull()
  })

  it('saves Premium and Internal admin, and shows the analytics capability', async () => {
    serveAdmin({
      respond: respondWith(accessSubject(), (body) =>
        HttpResponse.json({
          ...accessSubject(),
          productTier: body['productTier'],
          capabilities: body['productTier'] === 'premium' ? ['analytics'] : [],
          isAdministrator: body['isAdministrator'],
          actorAdministratorRemoved: false,
        }),
      ),
    })
    await renderApp()
    await lookUp('collector@example.test')
    const subject = await loadedSubject()

    await fireEvent.update(within(subject).getByLabelText('Product tier'), 'premium')
    const admin = within(subject).getByLabelText('Internal admin') as HTMLSelectElement
    admin.selectedIndex = 1
    await fireEvent.change(admin)
    await fireEvent.click(within(subject).getByRole('button', { name: 'Save Product Access' }))

    await waitFor(() =>
      expect(screen.getByTestId('admin-product-access-outcome').textContent?.trim()).toBe(
        'Updated product access for collector@example.test.',
      ),
    )
    expect(requestsTo(`PATCH ${updateUrl(subjectId)}`)).toEqual([
      `PATCH ${updateUrl(subjectId)} {"productTier":"premium","isAdministrator":true}`,
    ])
    const updated = await loadedSubject()
    expect(within(updated).getAllByText('Premium').length).toBeGreaterThan(0)
    expect(within(updated).getByText('Analytics')).toBeTruthy()
    expect(within(updated).getByText('Internal admin access enabled.')).toBeTruthy()
    expect(within(updated).getByText('Admin', { selector: 'span' })).toBeTruthy()
    // Someone else's tier: the session status is not read again.
    expect(sessionReads).toBe(1)
  })

  it('keeps lookup validation beside the email field, announced, with focus on the field', async () => {
    serveAdmin({ respond: (endpoint) => (endpoint === `POST ${lookupUrl}` ? validation({ email: ["can't be blank"] }) : undefined) })
    await renderApp()
    await lookUp('   ')

    await waitFor(() =>
      expect(screen.getByTestId('admin-product-access-alert').textContent?.trim()).toBe(
        'Enter a valid user email to inspect product access.',
      ),
    )
    const input = screen.getByLabelText('User email')
    expect(input.getAttribute('aria-invalid')).toBe('true')
    const error = document.getElementById(input.getAttribute('aria-describedby') ?? '')
    expect(error?.textContent?.trim()).toBe("can't be blank")
    await waitFor(() => expect(document.activeElement).toBe(input))
    expect(screen.getByTestId('admin-product-access-empty')).toBeTruthy()
  })

  it('reads an unknown email as not found, beside the field, and keeps the empty state', async () => {
    serveAdmin({
      respond: (endpoint) => (endpoint === `POST ${lookupUrl}` ? problem(404, 'urn:grimoire:problem:account-not-found') : undefined),
    })
    await renderApp()
    await lookUp(' Missing@Example.com ')

    await waitFor(() =>
      expect(screen.getByTestId('admin-product-access-alert').textContent?.trim()).toBe('No user was found for missing@example.com.'),
    )
    const input = screen.getByLabelText('User email')
    expect(document.getElementById(input.getAttribute('aria-describedby') ?? '')?.textContent?.trim()).toBe(
      'No user was found for missing@example.com.',
    )
    expect(screen.getByTestId('admin-product-access-empty')).toBeTruthy()
  })

  it('a failed lookup clears the subject shown before it', async () => {
    let calls = 0
    serveAdmin({
      respond: (endpoint) => {
        if (endpoint !== `POST ${lookupUrl}`) {
          return undefined
        }
        calls += 1
        return calls === 1 ? HttpResponse.json(accessSubject()) : problem(404, 'urn:grimoire:problem:account-not-found')
      },
    })
    await renderApp()
    await lookUp('collector@example.test')
    await loadedSubject()

    await lookUp('missing@example.com')
    await within(productAccess()).findByTestId('admin-product-access-empty')
    expect(screen.queryByTestId('admin-product-access-subject')).toBeNull()
  })

  it('shows an invalid tier beside Product tier and the final-administrator refusal beside Internal admin', async () => {
    let answer = validation({ productTier: ['is invalid'] })
    serveAdmin({ respond: respondWith(accessSubject({ userId, email: operatorEmail, isAdministrator: true }), () => answer) })
    await renderApp()
    await lookUp(operatorEmail)
    let subject = await loadedSubject()

    await fireEvent.click(within(subject).getByRole('button', { name: 'Save Product Access' }))
    await waitFor(() =>
      expect(screen.getByTestId('admin-product-access-alert').textContent?.trim()).toBe(
        'Product access could not be updated. Fix the highlighted fields and try again.',
      ),
    )
    const tier = within(subject).getByLabelText('Product tier')
    expect(tier.getAttribute('aria-invalid')).toBe('true')
    expect(document.getElementById(tier.getAttribute('aria-describedby') ?? '')?.textContent?.trim()).toBe('is invalid')
    await waitFor(() => expect(document.activeElement).toBe(tier))

    answer = validation({ isAdministrator: ['must leave at least one internal admin in the system'] })
    subject = await loadedSubject()
    const admin = within(subject).getByLabelText('Internal admin') as HTMLSelectElement
    admin.selectedIndex = 0
    await fireEvent.change(admin)
    await fireEvent.click(within(subject).getByRole('button', { name: 'Save Product Access' }))

    await waitFor(() => expect(admin.getAttribute('aria-invalid')).toBe('true'))
    expect(document.getElementById(admin.getAttribute('aria-describedby') ?? '')?.textContent?.trim()).toBe(
      'must leave at least one internal admin in the system',
    )
    expect(tier.getAttribute('aria-invalid')).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(admin))
    // Nothing changed: the subject still reads as an administrator, and the console stays.
    expect(within(subject).getByText('Internal admin access enabled.')).toBeTruthy()
    expect(window.location.pathname).toBe('/admin')
  })

  it('reads an update for an account gone since the lookup as not found, back to the empty state', async () => {
    serveAdmin({ respond: respondWith(accessSubject(), () => problem(404, 'urn:grimoire:problem:account-not-found')) })
    await renderApp()
    await lookUp('collector@example.test')
    const subject = await loadedSubject()

    await fireEvent.click(within(subject).getByRole('button', { name: 'Save Product Access' }))
    await waitFor(() =>
      expect(screen.getByTestId('admin-product-access-alert').textContent?.trim()).toBe(
        'No user was found for collector@example.test. Load a user before saving product access changes.',
      ),
    )
    expect(screen.getByTestId('admin-product-access-empty')).toBeTruthy()
    await waitFor(() => expect(document.activeElement).toBe(screen.getByLabelText('User email')))
  })

  it('after a self-demotion, announces the closing console, rereads the session, and leaves for home', async () => {
    serveAdmin({
      respond: respondWith(accessSubject({ userId, email: operatorEmail, isAdministrator: true }), (body) => {
        // The server applied it: the next session read no longer names an administrator.
        isAdministrator = false
        return HttpResponse.json({
          userId,
          email: operatorEmail,
          productTier: body['productTier'],
          capabilities: [],
          isAdministrator: false,
          actorAdministratorRemoved: true,
        })
      }),
    })
    await renderApp()
    await lookUp(operatorEmail)
    const subject = await loadedSubject()
    const admin = within(subject).getByLabelText('Internal admin') as HTMLSelectElement
    admin.selectedIndex = 0
    await fireEvent.change(admin)
    await fireEvent.click(within(subject).getByRole('button', { name: 'Save Product Access' }))

    await waitFor(() => expect(window.location.pathname).toBe('/'))
    await waitFor(() =>
      expect(announcer().textContent).toBe(
        `Updated product access for ${operatorEmail}. Your admin access was removed, so the admin console is closing.`,
      ),
    )
    // The console closed without the reader asking: the notice on the home page says why, and stays.
    const closing = `Updated product access for ${operatorEmail}. Your admin access was removed, so the admin console is closing.`
    expect(notices.value.map(({ tone, text, timed }) => ({ tone, text, timed }))).toEqual([{ tone: 'success', text: closing, timed: false }])
    const shown = await within(await screen.findByRole('region', { name: 'Notices' })).findByText(closing)
    expect(shown.closest('[data-tone]')?.getAttribute('data-tone')).toBe('success')
    await waitFor(() => expect(sessionReads).toBe(2))
    // A closed menu renders no item: read the open menu, and see Settings there, when Admin has gone.
    await waitFor(async () => {
      const links = within(await openAccountMenu())
        .getAllByRole('link')
        .map((item) => item.textContent?.trim())
      expect(links).toContain('Settings')
      expect(links).not.toContain('Admin')
    })
    expect(screen.queryByTestId('admin-section-product-access')).toBeNull()
    // The recheck leaves the generic denial unsaid.
    expect(announcer().textContent).not.toBe(deniedMessage)
    expect(notices.value.map((notice) => notice.text)).toEqual([closing])
  })

  it('rereads the session after the caller changes their own tier', async () => {
    serveAdmin({
      respond: respondWith(accessSubject({ userId, email: operatorEmail, isAdministrator: true }), () =>
        HttpResponse.json({
          userId,
          email: operatorEmail,
          productTier: 'premium',
          capabilities: ['analytics'],
          isAdministrator: true,
          actorAdministratorRemoved: false,
        }),
      ),
    })
    await renderApp()
    await lookUp(operatorEmail)
    const subject = await loadedSubject()
    await fireEvent.update(within(subject).getByLabelText('Product tier'), 'premium')
    await fireEvent.click(within(subject).getByRole('button', { name: 'Save Product Access' }))

    await waitFor(() => expect(sessionReads).toBe(2))
    expect(window.location.pathname).toBe('/admin')
  })

  it('a 403 from a lookup leaves the console with the denial', async () => {
    serveAdmin({
      respond: (endpoint) => {
        if (endpoint === `POST ${lookupUrl}`) {
          isAdministrator = false
          return problem(403, 'urn:grimoire:problem:forbidden')
        }
        return undefined
      },
    })
    await renderApp()
    await lookUp('collector@example.test')

    await waitFor(() => expect(window.location.pathname).toBe('/'))
    await waitFor(() => expect(announcer().textContent).toBe(deniedMessage))
    expect(screen.queryByTestId('admin-section-usage')).toBeNull()
  })

  it('reports a lookup that fails for another reason without a field error', async () => {
    serveAdmin({ respond: () => undefined })
    await renderApp()
    await lookUp('collector@example.test')

    await waitFor(() =>
      expect(screen.getByTestId('admin-product-access-alert').textContent?.trim()).toBe('Product access could not be loaded right now.'),
    )
    expect(screen.getByLabelText('User email').getAttribute('aria-invalid')).toBeNull()
  })
})

describe('usage', () => {
  it('shows a loading state, then both sources, the retry counts, and the feed newest first', async () => {
    let release: (() => void) | undefined
    serveAdmin({
      usage: async () => {
        await new Promise<void>((resolve) => {
          release = resolve
        })
        return HttpResponse.json(adminUsage())
      },
    })
    await renderApp()

    await waitFor(() => expect(within(usageSection()).getByText('Loading usage…')).toBeTruthy())
    // The console renders on its own read while usage is still loading.
    await screen.findByText('Cross-Domain Summaries', {}, { timeout: 3000 })
    await waitFor(() => expect(release).toBeDefined())
    release?.()

    const events = await within(usageSection()).findByTestId('admin-usage-card-product-events')
    expect(within(events).getByText('Available')).toBeTruthy()
    expect(within(events).getByText('2 product events across 2 users in the last 7 days.')).toBeTruthy()
    expect(within(events).getByText('2026-11-24 10:00:00Z')).toBeTruthy()
    const snapshots = within(usageSection()).getByTestId('admin-usage-card-analytics-snapshots')
    expect(within(snapshots).getByText('2 daily snapshot rows refreshed across 2 users in the last 7 days.')).toBeTruthy()
    const retry = (label: string) => within(snapshots).getByText(label).nextElementSibling?.textContent?.trim()
    expect(retry('Waiting retries')).toBe('1')
    expect(retry('Abandoned retries')).toBe('1')
    expect(within(usageSection()).queryByTestId('admin-usage-degraded')).toBeNull()

    const feed = within(usageSection()).getByRole('list', { name: 'Recent usage activity' })
    // Each item: its source badge, title, detail, and time.
    const items = within(feed)
      .getAllByRole('listitem')
      .map((item) => Array.from(item.querySelectorAll('span, p'), (part) => part.textContent?.trim()).join(' | '))
    expect(items).toEqual([
      'Product event | Collection card saved | Card form • Pack • Mobile | 2026-11-24 10:00:00Z',
      'Analytics snapshot | Analytics snapshot refreshed | Analytics page • Snapshot date 2026-11-24 • 2 unique cards • 1 priced group • $5.00 | 2026-11-24 09:00:00Z',
      'Product event | Value surface engaged | Collection index • Collection overview • Desktop | 2026-11-24 08:00:00Z',
      'Analytics snapshot | Analytics snapshot refreshed | Collection update • Snapshot date 2026-11-23 • 1 unique card • 0 priced groups • 1 missing price group • $0.00 | 2026-11-23 09:00:00Z',
    ])
    expect(requestsTo(`GET ${usageUrl}`)).toHaveLength(1)
  })

  it('labels an Add One undone on Quick Add', async () => {
    const undone = productEvent({
      eventName: 'collection_add_undone',
      surface: 'quick_add',
      deviceClass: 'desktop',
      acquisitionContext: null,
    })
    serveAdmin({
      usage: usageBody(() =>
        adminUsage({
          productEvents: { status: 'ok', count: 1, distinctUsers: 1, latestAt: undone.occurredAt, recent: [undone] },
        }),
      ),
    })
    await renderApp()

    const feed = await within(usageSection()).findByRole('list', { name: 'Recent usage activity' }, { timeout: 3000 })
    const item = within(feed).getAllByRole('listitem')[0]
    expect(Array.from(item?.querySelectorAll('span, p') ?? [], (part) => part.textContent?.trim())).toEqual([
      'Product event',
      'Collection add undone',
      'Quick add • Desktop',
      '2026-11-24 10:00:00Z',
    ])
  })

  it('names a failed product-event source as degraded, never zero, and still shows snapshots and retries', async () => {
    serveAdmin({ usage: usageBody(() => adminUsage({ productEvents: failedEvents })) })
    await renderApp()

    const degraded = await within(usageSection()).findByTestId('admin-usage-degraded', {}, { timeout: 3000 })
    expect(degraded.textContent?.trim()).toBe('Product events could not be loaded. The remaining usage data is still shown below.')
    const events = within(usageSection()).getByTestId('admin-usage-card-product-events')
    expect(within(events).getByText('Unavailable', { selector: 'span' })).toBeTruthy()
    expect(
      within(events).getByText(
        'Collection-interaction telemetry is unavailable right now. Inspect server logs before trusting this card.',
      ),
    ).toBeTruthy()
    expect(within(events).getByText('Recent window').nextElementSibling?.textContent?.trim()).toBe('—')
    expect(within(events).getByText('Users').nextElementSibling?.textContent?.trim()).toBe('—')
    expect(within(events).getByText('Latest activity').nextElementSibling?.textContent?.trim()).toBe('Unavailable')
    expect(within(events).queryByText(/No product events were recorded/u)).toBeNull()

    const snapshots = within(usageSection()).getByTestId('admin-usage-card-analytics-snapshots')
    expect(within(snapshots).getByText('Available')).toBeTruthy()
    expect(within(snapshots).getByText('2 daily snapshot rows refreshed across 2 users in the last 7 days.')).toBeTruthy()
    expect(within(snapshots).getByText('Waiting retries').nextElementSibling?.textContent?.trim()).toBe('1')
    const feed = within(usageSection()).getByRole('list', { name: 'Recent usage activity' })
    expect(within(feed).getAllByRole('listitem')).toHaveLength(2)
  })

  it('names both sources when both fail, with their retry counts unknown', async () => {
    serveAdmin({ usage: usageBody(() => adminUsage({ productEvents: failedEvents, analyticsSnapshots: failedSnapshots })) })
    await renderApp()

    const degraded = await within(usageSection()).findByTestId('admin-usage-degraded', {}, { timeout: 3000 })
    expect(degraded.textContent?.trim()).toBe(
      'Product events and Analytics snapshots could not be loaded. The remaining usage data is still shown below.',
    )
    const snapshots = within(usageSection()).getByTestId('admin-usage-card-analytics-snapshots')
    expect(within(snapshots).getByText('Waiting retries').nextElementSibling?.textContent?.trim()).toBe('—')
    expect(within(snapshots).getByText('Abandoned retries').nextElementSibling?.textContent?.trim()).toBe('—')
    expect(within(usageSection()).getByTestId('admin-usage-activity-empty').textContent?.trim()).toBe(
      'No recent activity to show from the sources that loaded.',
    )
  })

  it('says nothing was recorded when both sources load empty', async () => {
    const empty = { status: 'ok' as const, count: 0, distinctUsers: 0, latestAt: null, recent: [] }
    serveAdmin({
      usage: usageBody(() =>
        adminUsage({ productEvents: empty, analyticsSnapshots: { ...empty, captureRetries: { waiting: 0, abandoned: 0 } } }),
      ),
    })
    await renderApp()

    const feedEmpty = await within(usageSection()).findByTestId('admin-usage-activity-empty', {}, { timeout: 3000 })
    expect(feedEmpty.textContent?.trim()).toBe('No product events or analytics snapshots have been recorded yet.')
    expect(within(usageSection()).getByText('No product events were recorded in the last 7 days.')).toBeTruthy()
    expect(within(usageSection()).getByText('No daily analytics snapshot rows were refreshed in the last 7 days.')).toBeTruthy()
    expect(within(usageSection()).getAllByText('No recent activity')).toHaveLength(2)
  })

  it('renders the section degraded while analytics is unavailable, and the console still renders', async () => {
    let unavailable = true
    serveAdmin({
      usage: () =>
        unavailable
          ? problem(503, 'urn:grimoire:problem:analytics-unavailable', { analyticsState: 'absent' })
          : HttpResponse.json(adminUsage()),
    })
    await renderApp()

    const panel = await within(usageSection()).findByTestId('admin-usage-failed', {}, { timeout: 3000 })
    expect(panel.textContent).toContain(
      'Usage telemetry is degraded right now. Retry the page or inspect the server logs before trusting usage counts.',
    )
    expect(panel.textContent).toContain(traceId)
    expect(await screen.findByRole('heading', { level: 2, name: 'Cross-Domain Summaries' })).toBeTruthy()
    expect(screen.getByTestId('admin-section-product-access')).toBeTruthy()

    unavailable = false
    const retry = within(panel).getByRole('button', { name: 'Retry Usage' })
    retry.focus()
    await fireEvent.click(retry)
    await within(usageSection()).findByTestId('admin-usage-card-product-events')
    expect(requestsTo(`GET ${usageUrl}`)).toHaveLength(2)
    // The retry button left with the failed view; focus moved to the section heading.
    await waitFor(() =>
      expect(document.activeElement).toBe(within(usageSection()).getByRole('heading', { level: 2, name: 'Operator Visibility' })),
    )
  })

  it('loads on its own when the console read fails, and shows its own failure when it fails', async () => {
    serveAdmin({
      console: () => problem(500, 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1'),
      usage: () => problem(500, 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1'),
    })
    await renderApp()

    await screen.findByRole('heading', { level: 2, name: 'Console Request Failed' }, { timeout: 3000 })
    const panel = await within(usageSection()).findByTestId('admin-usage-failed')
    expect(panel.textContent).toContain('Usage could not be loaded. This is usually temporary.')
    expect(screen.getByTestId('admin-section-product-access')).toBeTruthy()
  })

  it('takes no push updates: focus does not reread usage, and Reload Usage does', async () => {
    serveAdmin()
    await renderApp()
    await within(usageSection()).findByTestId('admin-usage-card-product-events', {}, { timeout: 3000 })

    window.dispatchEvent(new Event('focus'))
    // TanStack Query refetches on focus through `visibilitychange`, not the window `focus` event.
    window.dispatchEvent(new Event('visibilitychange'))
    await waitFor(() => expect(sessionReads).toBe(2))
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(requestsTo(`GET ${usageUrl}`)).toHaveLength(1)

    await fireEvent.click(within(usageSection()).getByRole('button', { name: 'Reload Usage' }))
    await waitFor(() => expect(requestsTo(`GET ${usageUrl}`)).toHaveLength(2))
    // The console was not read again by the usage reload.
    expect(requestsTo(`POST ${consoleUrl}`)).toHaveLength(1)
  })

  it('a 403 from the usage read leaves the console with the denial', async () => {
    serveAdmin({
      usage: () => {
        isAdministrator = false
        return problem(403, 'urn:grimoire:problem:forbidden')
      },
    })
    await renderApp()

    await waitFor(() => expect(window.location.pathname).toBe('/'))
    await waitFor(() => expect(announcer().textContent).toBe(deniedMessage))
  })
})
