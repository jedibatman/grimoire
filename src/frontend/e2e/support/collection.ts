import type { Page } from '@playwright/test'

import { expect } from './fixtures'

// Collection e2e helpers. The seeded collection fixture users sign in through a stored session
// (`catalogAccount: 'collection-owner'` or `'collection-other'`), once per project.

/** The app-wide polite announcer, where saves and deletes report their outcome. */
export function appAnnouncer(page: Page) {
  return page.getByTestId('app-announcer')
}

/** The polite live region on the collection routes. */
export function collectionStatus(page: Page) {
  return page.locator('.collection-status')
}

/**
 * Creates a manual entry through `/cards/new` and waits for the list. Only for fresh
 * `uniqueEmail` users: the seeded fixture users stay read-only.
 */
export async function createManualCard(page: Page, baseUrl: string, name: string): Promise<void> {
  await page.goto(new URL('/cards/new?game=other&acquisition_context=manual', baseUrl).href)
  await page.getByRole('textbox', { name: 'Card name' }).fill(name)
  await page.getByRole('combobox', { name: 'Finish' }).selectOption('nonfoil')
  await page.getByRole('button', { name: 'Save Card' }).click()
  await expect(page).toHaveURL(/\/cards$/u)
  await expect(page.getByRole('link', { name, exact: true })).toBeVisible()
}
