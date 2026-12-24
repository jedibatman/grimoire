import { fireEvent, screen, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'

import { listResponse } from './collectionFixtures'

/**
 * Test support for Vitest suites that render `AppShell`. A signed-in user's Glossary, Settings,
 * Admin, and Sign Out controls are in the account menu, which renders nothing while it is closed:
 * a suite reaches them through these helpers, and opens the menu before it asserts that an item
 * is absent, because a closed menu hides every item.
 */

/** Resolves once the Account button is in the document. */
export function findSignedIn(): Promise<HTMLElement> {
  return screen.findByRole('button', { name: 'Account' })
}

/** Presses Account if the menu is closed, and returns the Account navigation element. */
export async function openAccountMenu(): Promise<HTMLElement> {
  const button = await findSignedIn()
  if (button.getAttribute('aria-expanded') !== 'true') {
    await fireEvent.click(button)
  }
  return screen.getByRole('navigation', { name: 'Account' })
}

/** Opens the menu and presses Sign Out. */
export async function pressSignOut(): Promise<void> {
  const menu = await openAccountMenu()
  await fireEvent.click(within(menu).getByRole('button', { name: 'Sign Out' }))
}

/**
 * Answers for the two reads the signed-in start page makes: an empty collection and no decks. A
 * suite whose server refuses unhandled requests adds these when it renders a signed-in `/`.
 */
export function homeReadHandlers() {
  return [
    http.get('/app-api/collection/cards', () =>
      HttpResponse.json(
        listResponse([], {
          stats: {
            total_value_usd: null,
            total_value_usd_display: null,
            total_copies: 0,
            unique_cards: 0,
            different_cards: 0,
            priced_groups: 0,
            missing_finish_groups: 0,
            missing_price_groups: 0,
          },
        }),
      ),
    ),
    http.get('/app-api/decks', () => HttpResponse.json({ decks: [] })),
  ]
}
