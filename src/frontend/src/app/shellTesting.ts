import { fireEvent, screen, within } from '@testing-library/vue'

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
