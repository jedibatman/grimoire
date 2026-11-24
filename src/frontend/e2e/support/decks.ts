import type { Page } from '@playwright/test'

import { expect, server, signIn, uniqueEmail } from './fixtures'

// Deck e2e helpers. Deck journeys and the deck accessibility rows sign in fresh `uniqueEmail`
// users on the `accounts` server (catalog fixture plus the deck catalog supplement, raised
// access-request limits) and make their own decks, so nothing is shared between tests.

/** Oracle cards in the e2e catalog fixture and the deck catalog supplement. */
export const deckCards = {
  atraxa: '7e6b9b59-cd68-4e3c-827b-38833c92d6eb',
  counterspell: 'cc187110-1148-4090-bbb8-e205694a39f5',
  solRing: '6ad8011d-3471-4369-9d68-b264cc027487',
  island: 'b2c6aa39-2d2a-459c-a555-fb48ba993373',
} as const

/** A deck identifier no user holds. */
export const unknownDeckId = '8fffffff-ffff-4fff-8fff-ffffffffffff'

export function deckServer(): string {
  return server('accounts')
}

export function deckAt(path: string): string {
  return new URL(path, deckServer()).href
}

/** Signs a fresh user in on the deck server and returns their address. */
export async function signInDeckUser(page: Page, label: string): Promise<string> {
  const email = uniqueEmail(`decks-${label}`)
  await signIn(page, deckServer(), { email })
  return email
}

export interface DeckSeed {
  name: string
  format?: string
  notes?: string | null
  importText?: string | null
}

/**
 * Makes a deck through the browser API as the signed-in user, the way the app sends it (the
 * antiforgery header and the expected user), and returns its id. For setup only: journeys that
 * are about creating a deck use the form.
 */
export async function createDeck(page: Page, seed: DeckSeed): Promise<string> {
  const id = await page.evaluate(async (body) => {
    const session = (await (await fetch('/app-api/account/session')).json()) as { userId: string }
    const token = (await (await fetch('/app-api/account/antiforgery')).json()) as { token: string; headerName: string }
    const response = await fetch('/app-api/decks', {
      method: 'POST',
      headers: {
        Accept: 'application/json',
        'Content-Type': 'application/json',
        [token.headerName]: token.token,
        'X-Grimoire-Expected-User': session.userId,
      },
      body: JSON.stringify(body),
    })
    if (response.status !== 201) {
      throw new Error(`Creating a deck answered ${String(response.status)}: ${await response.text()}`)
    }
    return ((await response.json()) as { deck: { id: string } }).deck.id
  }, {
    name: seed.name,
    format: seed.format ?? 'commander',
    notes: seed.notes ?? null,
    importText: seed.importText ?? null,
  })
  expect(id).toMatch(/^[0-9a-f-]{36}$/u)
  return id
}

/** Sends one more deck request as the signed-in user, outside the app, as another tab would. */
export async function sendDeckRequest(
  page: Page,
  method: 'GET' | 'PATCH' | 'PUT' | 'POST' | 'DELETE',
  path: string,
  body: unknown,
): Promise<{ status: number; body: unknown }> {
  return page.evaluate(
    async ({ method, path, body }) => {
      const session = (await (await fetch('/app-api/account/session')).json()) as { userId: string }
      const token = (await (await fetch('/app-api/account/antiforgery')).json()) as { token: string; headerName: string }
      const response = await fetch(path, {
        method,
        headers: {
          Accept: 'application/json',
          'Content-Type': 'application/json',
          [token.headerName]: token.token,
          'X-Grimoire-Expected-User': session.userId,
        },
        body: body === null || method === 'GET' ? null : JSON.stringify(body),
      })
      const text = await response.text()
      return { status: response.status, body: text === '' ? null : (JSON.parse(text) as unknown) }
    },
    { method, path, body },
  )
}

/** Opens a deck workspace and waits until its cards are on screen. */
export async function openDeck(page: Page, id: string, query = ''): Promise<void> {
  await page.goto(deckAt(`/decks/${id}${query}`))
  await expect(page.getByRole('heading', { level: 2, name: 'Cards', exact: true })).toBeVisible()
}

/** The workspace's polite status line, and the list's. */
export function deckStatus(page: Page) {
  return page.locator('.deck-status')
}

export function importPanel(page: Page) {
  return page.getByRole('region', { name: 'Import A Deck List' })
}

export function canvas(page: Page) {
  return page.getByRole('region', { name: 'Cards', exact: true })
}

/** The canvas's "N cards · N copies" line. */
export function canvasCounts(page: Page) {
  return canvas(page).locator('.canvas-header .field-hint')
}

export function addCards(page: Page) {
  return page.getByRole('region', { name: 'Add Cards' })
}

export function commandZone(page: Page) {
  return page.getByRole('region', { name: 'Command Zone' })
}

/** Searches the workspace's catalog search and waits for its results. */
export async function searchCards(page: Page, query: string): Promise<void> {
  const panel = addCards(page)
  await panel.getByLabel('Card name').fill(query)
  await panel.getByRole('button', { name: 'Search', exact: true }).click()
  await expect(panel.locator('.deck-search-status')).toHaveText(/found\. Choose one to add to/u)
}

/** The deck's construction as the server holds it, read as the signed-in user. */
export async function readDeck(
  page: Page,
  id: string,
): Promise<{ entries: { section: string; oracleCardId: string; quantity: number }[]; commanders: { oracleCardId: string }[] }> {
  const answer = await sendDeckRequest(page, 'GET', `/app-api/decks/${id}`, null)
  expect(answer.status).toBe(200)
  return answer.body as Awaited<ReturnType<typeof readDeck>>
}
