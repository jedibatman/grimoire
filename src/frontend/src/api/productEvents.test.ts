import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'

import { expectedUserHeader, forgetAntiforgeryToken, setExpectedUser } from './client'
import { setProductEventsEnabled, submitProductEvent, type ProductEvent } from './productEvents'

const eventsUrl = '/app-api/analytics/events'
const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'

interface Received {
  body: unknown
  token: string | null
  expectedUser: string | null
}

let received: Received[] = []

const server = setupServer(
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  http.post(eventsUrl, async ({ request }) => {
    received.push({
      body: await request.json(),
      token: request.headers.get('X-XSRF-TOKEN'),
      expectedUser: request.headers.get(expectedUserHeader),
    })
    return new HttpResponse(null, { status: 204 })
  }),
)

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => {
  server.resetHandlers()
  received = []
  setProductEventsEnabled(false)
  setExpectedUser(null)
  forgetAntiforgeryToken()
})
afterAll(() => server.close())

const created: ProductEvent = {
  eventName: 'collection_card_created',
  surface: 'card_form',
  metadata: { cardId: '71000000-0000-4000-8000-0000000000ff', catalogPrintId: null, quantity: 4, saveMode: 'save' },
}

describe('product events', () => {
  it('sends nothing while switched off', async () => {
    setProductEventsEnabled(false)
    let requests = 0
    server.events.on('request:start', () => {
      requests += 1
    })
    await submitProductEvent(created, 'desktop')
    server.events.removeAllListeners()

    expect(requests).toBe(0)
  })

  it('posts the event with its device class, leaving absent members out, under request protection', async () => {
    setProductEventsEnabled(true)
    setExpectedUser(userId)

    await submitProductEvent(created, 'tablet')
    await submitProductEvent(
      { eventName: 'pack_set_selected', surface: 'catalog_index', metadata: { setCode: 'M10' } },
      'unknown',
    )

    expect(received).toEqual([
      {
        body: {
          eventName: 'collection_card_created',
          surface: 'card_form',
          deviceClass: 'tablet',
          metadata: { cardId: '71000000-0000-4000-8000-0000000000ff', catalogPrintId: null, quantity: 4, saveMode: 'save' },
        },
        token: 'token-1',
        expectedUser: userId,
      },
      {
        body: { eventName: 'pack_set_selected', surface: 'catalog_index', deviceClass: 'unknown', metadata: { setCode: 'M10' } },
        token: 'token-1',
        expectedUser: userId,
      },
    ])
  })

  it('posts an Add One from Quick Add and the catalog, and each Undo, with no metadata on an Undo', async () => {
    setProductEventsEnabled(true)
    const metadata = {
      cardId: '71000000-0000-4000-8000-0000000000ff',
      catalogPrintId: '72000000-0000-4000-8000-0000000000ff',
      quantity: 2,
      saveMode: 'add_one',
    } as const
    const events: ProductEvent[] = [
      { eventName: 'collection_card_created', surface: 'quick_add', metadata },
      { eventName: 'collection_add_undone', surface: 'quick_add' },
      { eventName: 'collection_card_created', surface: 'catalog_show', acquisitionContext: 'single_card', metadata },
      { eventName: 'collection_add_undone', surface: 'catalog_show', acquisitionContext: 'single_card' },
    ]
    // @ts-expect-error An Undo is recorded only on Quick Add and the catalog page.
    const refused: ProductEvent = { eventName: 'collection_add_undone', surface: 'card_form' }
    expect(refused.surface).toBe('card_form')

    for (const event of events) {
      await submitProductEvent(event, 'desktop')
    }

    expect(received.map(({ body }) => body)).toEqual([
      { eventName: 'collection_card_created', surface: 'quick_add', deviceClass: 'desktop', metadata },
      { eventName: 'collection_add_undone', surface: 'quick_add', deviceClass: 'desktop' },
      {
        eventName: 'collection_card_created',
        surface: 'catalog_show',
        acquisitionContext: 'single_card',
        deviceClass: 'desktop',
        metadata,
      },
      { eventName: 'collection_add_undone', surface: 'catalog_show', acquisitionContext: 'single_card', deviceClass: 'desktop' },
    ])
  })

  it.each([
    ['a validation problem', () => HttpResponse.json({ type: 'urn:grimoire:problem:validation' }, { status: 400 })],
    ['an unavailable route', () => HttpResponse.json({ type: 'urn:grimoire:problem:analytics-unavailable' }, { status: 503 })],
    ['a body that is too large', () => new HttpResponse(null, { status: 413 })],
    ['a network failure', () => HttpResponse.error()],
  ])('resolves without retrying after %s', async (_name, answer) => {
    setProductEventsEnabled(true)
    let attempts = 0
    server.use(
      http.post(eventsUrl, () => {
        attempts += 1
        return answer()
      }),
    )

    await expect(submitProductEvent(created, 'desktop')).resolves.toBeUndefined()
    expect(attempts).toBe(1)
  })
})
