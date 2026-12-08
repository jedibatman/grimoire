import type { Page } from '@playwright/test'

import { collectionStatus } from './support/collection'
import { expect, server, test } from './support/fixtures'

// Collection lookup journeys. The search reads the seeded collection fixture owner's groups
// (Lightning Bolt, Fire // Ice, Counterspell, Pikachu, and Wastes) and changes nothing.

function at(path: string): string {
  return new URL(path, server('available')).href
}

/** The names of the listed groups, in order. */
function rowNames(page: Page) {
  return page.locator('.card-row-name')
}

function searchField(page: Page) {
  return page.getByRole('searchbox', { name: 'Search Your Collection' })
}

test.describe('collection search, seeded fixture owner (read only)', () => {
  test.use({ catalogServer: 'available', catalogAccount: 'collection-owner' })

  test('search by name, set code, and note; reload keeps the search; Clear Search', async ({ page }) => {
    await page.goto(at('/cards'))
    await expect(rowNames(page)).toHaveCount(5)

    // By name, written to the address by replace after typing pauses.
    await searchField(page).fill('bolt')
    await expect(page).toHaveURL(/\/cards\?q=bolt$/u)
    await expect(rowNames(page)).toHaveText(['Lightning Bolt'])
    await expect(collectionStatus(page)).toHaveText('1 of 5 groups match “bolt”, by name.')
    await expect(page.locator('mark.search-match')).toHaveText(['Bolt'])

    // By set code, applied at once with Enter.
    await searchField(page).fill('mh2')
    await searchField(page).press('Enter')
    await expect(page).toHaveURL(/\/cards\?q=mh2$/u)
    await expect(rowNames(page)).toHaveText(['Fire // Ice'])
    await expect(page.locator('mark.search-match')).toHaveText(['MH2'])

    // By a note.
    await searchField(page).fill('binder')
    await expect(page).toHaveURL(/\/cards\?q=binder$/u)
    await expect(rowNames(page)).toHaveText(['Wastes'])
    await expect(page.locator('.card-row-notes mark.search-match')).toHaveText(['binder'])

    // A reload keeps the search, and the tiles still describe the whole collection.
    await page.reload()
    await expect(searchField(page)).toHaveValue('binder')
    await expect(rowNames(page)).toHaveText(['Wastes'])
    await expect(collectionStatus(page)).toHaveText('1 of 5 groups match “binder”, by name.')

    // No match, then Clear Search restores every group and focuses the field.
    await searchField(page).fill('no such card')
    await searchField(page).press('Enter')
    await expect(page.getByRole('heading', { level: 2, name: 'No Matching Cards' })).toBeVisible()
    await expect(collectionStatus(page)).toHaveText('No groups match “no such card”.')
    await page.getByRole('button', { name: 'Clear Search' }).click()
    await expect(page).toHaveURL(/\/cards$/u)
    await expect(rowNames(page)).toHaveCount(5)
    await expect(searchField(page)).toBeFocused()
    await expect(searchField(page)).toHaveValue('')
  })
})
