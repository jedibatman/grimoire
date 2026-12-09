import type { Page } from '@playwright/test'

import { appAnnouncer, collectionStatus } from './support/collection'
import { boltCardId, expect, noticeStack, realProblem, server, signIn, test, uniqueEmail } from './support/fixtures'

// Product events and the premium analytics panel on the collection and catalog pages. Journeys
// that save cards sign in a fresh `uniqueEmail` user on the `accounts` server; the panel's
// entitled state reads the seeded premium analytics fixture user, which only renders.

const eventsPath = '/app-api/analytics/events'

function freshAt(path: string): string {
  return new URL(path, server('accounts')).href
}

/** Every product event the page posts, in order, as its JSON body. */
function recordEvents(page: Page): Record<string, unknown>[] {
  const events: Record<string, unknown>[] = []
  page.on('request', (request) => {
    if (request.method() === 'POST' && new URL(request.url()).pathname === eventsPath) {
      events.push(request.postDataJSON() as Record<string, unknown>)
    }
  })
  return events
}

/** The status of every product-event answer the page receives, in order. */
function recordEventAnswers(page: Page): number[] {
  const statuses: number[] = []
  page.on('response', (response) => {
    if (response.request().method() === 'POST' && new URL(response.url()).pathname === eventsPath) {
      statuses.push(response.status())
    }
  })
  return statuses
}

/** Opens `/cards`, sorts by highest value, and creates a card through Manual add. */
async function sortThenCreate(page: Page, name: string): Promise<void> {
  await page.goto(freshAt('/cards'))
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Collection')
  await page.getByRole('link', { name: /Manual add/u }).waitFor()
  await page.getByRole('button', { name: 'Review highest value' }).click()
  await expect(page).toHaveURL(/\/cards\?sort=value_desc$/u)
  await page.getByRole('link', { name: /Manual add/u }).click()
  await page.getByRole('textbox', { name: 'Card name' }).fill(name)
  await page.getByRole('combobox', { name: 'Finish' }).selectOption('nonfoil')
  await page.getByRole('button', { name: 'Save Card' }).click()
  await expect(page).toHaveURL(/\/cards$/u)
  await expect(appAnnouncer(page)).toHaveText('Card created successfully. View Card is available in Notices.')
  await expect(noticeStack(page)).toContainText('Card created successfully.')
  await expect(page.getByRole('link', { name, exact: true })).toBeVisible()
}

test.describe('product events', () => {
  test('entering, sorting, and creating at 700 pixels records each moment as a tablet', async ({ page }) => {
    await page.setViewportSize({ width: 700, height: 900 })
    await signIn(page, server('accounts'), { email: uniqueEmail('events-scenario') })
    const events = recordEvents(page)
    const answers = recordEventAnswers(page)

    await sortThenCreate(page, 'Event Proxy')

    await expect.poll(() => events.length).toBe(5)
    // The server records every one.
    await expect.poll(() => answers).toEqual([204, 204, 204, 204, 204])
    expect(events.map((event) => [event['eventName'], event['valueIntent'] ?? event['acquisitionContext'] ?? null])).toEqual([
      ['value_surface_engaged', 'collection_overview'],
      ['value_surface_engaged', 'highest_value_sort'],
      ['collection_add_context_selected', 'manual'],
      ['collection_card_created', 'manual'],
      ['value_surface_engaged', 'collection_overview'],
    ])
    expect(events.every((event) => event['deviceClass'] === 'tablet')).toBe(true)
    expect(events[3]).toMatchObject({
      surface: 'card_form',
      acquisitionContext: 'manual',
      metadata: { catalogPrintId: null, quantity: 1, saveMode: 'save' },
    })
  })

  test('a failing events route changes nothing on the page', async ({ page }) => {
    await signIn(page, server('accounts'), { email: uniqueEmail('events-failing') })
    const unavailable = JSON.stringify({
      ...(await realProblem(page.request, freshAt('/app-api/nope'), 404)),
      type: 'urn:grimoire:problem:analytics-unavailable',
      title: 'Analytics unavailable',
      status: 503,
    })
    let refused = 0
    await page.route(
      (url) => url.pathname === eventsPath,
      (route) => {
        refused += 1
        return route.fulfill({ status: 503, contentType: 'application/problem+json', body: unavailable })
      },
    )

    await sortThenCreate(page, 'Failing Event Proxy')

    await expect.poll(() => refused).toBe(5)
    await expect(collectionStatus(page)).toHaveText('Showing 1 group, by name.')
    await expect(page.getByRole('alert')).toHaveCount(0)
    await expect(appAnnouncer(page)).toHaveText('Card created successfully. View Card is available in Notices.')
    await expect(noticeStack(page)).toContainText('Card created successfully.')
  })

  test('the card detail page, the catalog add context, the opened set, and an add-print save', async ({ page }) => {
    await signIn(page, server('accounts'), { email: uniqueEmail('events-catalog') })
    const events = recordEvents(page)

    await page.goto(freshAt('/catalog/mtg/cards?acquisition_context=single_card'))
    await page.getByRole('radio', { name: 'Pack add' }).check()
    await page.getByRole('combobox', { name: 'Opened set' }).selectOption('TLE')
    await expect(page).toHaveURL(/sets%5B%5D=TLE|sets\[\]=TLE/u)
    // Both catalog events are sent before the next page load could drop them.
    await expect.poll(() => events.length).toBe(2)

    await page.goto(freshAt(`/catalog/mtg/cards/${boltCardId}?acquisition_context=pack&sets[]=TLE`))
    await page.getByRole('button', { name: 'Add this pack card' }).click()
    await page.getByRole('dialog', { name: 'Lightning Bolt' }).getByRole('button', { name: 'Save and add another' }).click()
    await expect(appAnnouncer(page)).toHaveText('Card created successfully. View In Collection is available in Notices.')
    await expect(noticeStack(page)).toContainText('Card created successfully.')

    await page.goto(freshAt('/cards'))
    await page.getByRole('link', { name: 'Lightning Bolt', exact: true }).click()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Lightning Bolt')
    const cardId = new URL(page.url()).pathname.split('/').at(-1)

    await expect.poll(() => events.length).toBe(5)
    expect(events.slice(0, 3)).toMatchObject([
      { eventName: 'collection_add_context_selected', surface: 'catalog_index', acquisitionContext: 'pack', metadata: { from: 'catalog_index' } },
      { eventName: 'pack_set_selected', surface: 'catalog_index', metadata: { setCode: 'TLE' } },
      {
        eventName: 'collection_card_created',
        surface: 'catalog_show',
        acquisitionContext: 'pack',
        metadata: { quantity: 1, saveMode: 'save_and_add_another' },
      },
    ])
    expect(events[3]).toMatchObject({ eventName: 'value_surface_engaged', valueIntent: 'collection_overview' })
    expect(events[4]).toMatchObject({ eventName: 'value_surface_engaged', surface: 'card_show', metadata: { cardId } })
  })
})

test.describe('Add One events', () => {
  test('an Add One and its Undo record the add_one creation and the undo on the catalog page', async ({ page }) => {
    await signIn(page, server('accounts'), { email: uniqueEmail('events-add-one') })
    const events = recordEvents(page)
    const answers = recordEventAnswers(page)

    await page.goto(freshAt(`/catalog/mtg/cards/${boltCardId}?acquisition_context=single_card`))
    await page.locator('.featured-panel').getByRole('button', { name: /^Add One / }).click()
    await expect(noticeStack(page)).toContainText(/^.*Added 1 Lightning Bolt \(.+\)\. You now own 1\./u)
    await noticeStack(page).getByRole('button', { name: 'Undo' }).click()
    await expect(noticeStack(page)).toContainText('Removed the copy of Lightning Bolt')

    await expect.poll(() => events.length).toBe(2)
    await expect.poll(() => answers).toEqual([204, 204])
    expect(events[0]).toMatchObject({
      eventName: 'collection_card_created',
      surface: 'catalog_show',
      acquisitionContext: 'single_card',
      metadata: { quantity: 1, saveMode: 'add_one' },
    })
    expect((events[0]?.['metadata'] as Record<string, unknown>)['catalogPrintId']).toMatch(/^[0-9a-f-]{36}$/u)
    expect(events[1]).toEqual({
      eventName: 'collection_add_undone',
      surface: 'catalog_show',
      acquisitionContext: 'single_card',
      deviceClass: expect.any(String),
    })
  })
})

test.describe('premium analytics panel, free user', () => {
  test('shows the locked message and a non-interactive label', async ({ page }) => {
    await signIn(page, server('accounts'), { email: uniqueEmail('panel-free') })
    await page.goto(freshAt('/cards'))
    const panel = page.getByRole('region', { name: 'Premium analytics' })

    await expect(panel.getByText('Locked for this account')).toBeVisible()
    await expect(panel.getByText(/Ask an operator to grant access/u)).toBeVisible()
    await expect(panel.getByRole('link')).toHaveCount(0)
    await expect(panel.getByRole('button')).toHaveCount(0)
  })
})

test.describe('premium analytics panel, premium user', () => {
  test.use({ catalogServer: 'available', catalogAccount: 'analytics-history' })

  test('shows the available message and the Open analytics link', async ({ page }) => {
    await page.goto(new URL('/cards', server('available')).href)
    const panel = page.getByRole('region', { name: 'Premium analytics' })

    await expect(panel.getByText('Your account can open the premium analytics dashboard right now.')).toBeVisible()
    await expect(panel.getByText('Locked for this account')).toHaveCount(0)
    await expect(panel.getByRole('link', { name: 'Open analytics' })).toHaveAttribute('href', '/analytics')
  })
})
