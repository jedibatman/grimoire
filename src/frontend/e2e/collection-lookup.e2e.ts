import type { Page } from '@playwright/test'

import { collectionStatus } from './support/collection'
import { boltCardId, expect, noticeStack, server, signIn, tabTo, test, uniqueEmail } from './support/fixtures'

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
    await expect(collectionStatus(page)).toHaveText('1 of 5 entries match “bolt”, by name.')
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
    await expect(collectionStatus(page)).toHaveText('1 of 5 entries match “binder”, by name.')

    // No match, then Clear Search restores every group and focuses the field.
    await searchField(page).fill('no such card')
    await searchField(page).press('Enter')
    await expect(page.getByRole('heading', { level: 2, name: 'No Matching Cards' })).toBeVisible()
    await expect(collectionStatus(page)).toHaveText('No entries match “no such card”.')
    await page.getByRole('button', { name: 'Clear Search' }).click()
    await expect(page).toHaveURL(/\/cards$/u)
    await expect(rowNames(page)).toHaveCount(5)
    await expect(searchField(page)).toBeFocused()
    await expect(searchField(page)).toHaveValue('')
  })
})

test.describe('Add One from catalog detail, fresh user', () => {
  function freshAt(path: string): string {
    return new URL(path, server('accounts')).href
  }

  test('Add One then Undo removes the copy; a copy edited in a second page before Undo is kept', async ({ page }) => {
    await signIn(page, server('accounts'), { email: uniqueEmail('add-one-undo') })
    await page.goto(freshAt(`/catalog/mtg/cards/${boltCardId}`))
    // The featured print is Lightning Bolt TLE #32.
    const featured = page.locator('.featured-panel')
    const addOne = featured.getByRole('button', { name: 'Add One TLE #32' })
    await expect(featured.locator('.owned-count')).toHaveText('Not Owned')

    // Add One, then Undo: the copy is gone again.
    await addOne.click()
    await expect(noticeStack(page)).toContainText('Added 1 Lightning Bolt (TLE #32). You now own 1.')
    await expect(featured.getByRole('link', { name: 'Owned: 1, Lightning Bolt in your collection' })).toBeVisible()
    await noticeStack(page).getByRole('button', { name: 'Undo' }).click()
    await expect(noticeStack(page)).toContainText('Removed the copy of Lightning Bolt (TLE #32).')
    await expect(noticeStack(page).getByRole('button', { name: 'Undo' })).toHaveCount(0)
    await expect(featured.locator('.owned-count')).toHaveText('Not Owned')

    // Add One, edit the new copy in a second page, then Undo: the edited copy stays.
    await addOne.click()
    await expect(noticeStack(page)).toContainText('Added 1 Lightning Bolt (TLE #32). You now own 1.')
    const second = await page.context().newPage()
    await second.goto(freshAt('/cards'))
    await second.getByRole('link', { name: 'Edit Lightning Bolt' }).click()
    await expect(second).toHaveURL(/\/cards\/[0-9a-f-]{36}\/edit/u)
    await second.getByRole('combobox', { name: 'Condition' }).selectOption('light_played')
    await second.getByRole('button', { name: 'Save Card' }).click()
    await expect(noticeStack(second)).toContainText('Card updated successfully.')
    await second.close()

    await page.bringToFront()
    await noticeStack(page).getByRole('button', { name: 'Undo' }).click()
    await expect(noticeStack(page)).toContainText(
      'The copy of Lightning Bolt (TLE #32) was changed after it was added, so it was kept.',
    )
    await expect(featured.getByRole('link', { name: 'Owned: 1, Lightning Bolt in your collection' })).toBeVisible()
    await page.goto(freshAt('/cards'))
    await expect(rowNames(page)).toHaveText(['Lightning Bolt'])
  })
})

test.describe('Quick Add, fresh user', () => {
  function freshAt(path: string): string {
    return new URL(path, server('accounts')).href
  }

  function cardName(page: Page) {
    return page.getByRole('combobox', { name: 'Card Name' })
  }

  function activeOption(page: Page) {
    return page.locator('#quick-add-options [role="option"][aria-selected="true"]')
  }

  function logRows(page: Page) {
    return page.getByRole('region', { name: 'Added This Visit' }).locator('li')
  }

  /** Types `text` into the focused Card Name field and adds the first option, which shows `option`. */
  async function addByKeyboard(page: Page, text: string, option: RegExp): Promise<void> {
    await page.keyboard.type(text)
    await expect(activeOption(page)).toHaveText(option)
    await page.keyboard.press('Enter')
  }

  test('add three cards by keyboard alone with settings, Undo one log row, and reload keeps the settings', async ({ page }) => {
    await signIn(page, server('accounts'), { email: uniqueEmail('quick-add') })
    await page.goto(freshAt('/cards'))

    // From the collection's Quick Add tile, by keyboard.
    await tabTo(page, page.getByRole('link', { name: /^Quick Add/u }), 40)
    await page.keyboard.press('Enter')
    await expect(page).toHaveURL(/\/cards\/quick-add$/u)
    await expect(page.getByRole('heading', { level: 1, name: 'Quick Add' })).toBeFocused()

    // Settings by keyboard: Foil by arrow key in the Finish radio group, then Light Played and SLD.
    const printDefault = page.getByRole('radio', { name: 'Print Default' })
    await tabTo(page, printDefault)
    await page.keyboard.press('ArrowRight')
    await expect(page.getByRole('radio', { name: 'Foil' })).toBeChecked()
    await expect(page).toHaveURL(/\/cards\/quick-add\?finish=foil$/u)
    // Each select by typing the start of its option while it has focus.
    await tabTo(page, page.getByRole('combobox', { name: 'Condition' }))
    await page.keyboard.type('Light')
    await expect(page.getByRole('combobox', { name: 'Condition' })).toHaveValue('light_played')
    await expect(page.getByRole('combobox', { name: 'Set' }).locator('option[value="SLD"]')).toHaveCount(1)
    await tabTo(page, page.getByRole('combobox', { name: 'Set' }))
    await page.keyboard.type('SLD')
    await expect(page.getByRole('combobox', { name: 'Set' })).toHaveValue('SLD')
    await expect(page).toHaveURL(/\/cards\/quick-add\?finish=foil&condition=light_played&set=SLD$/u)

    // Three adds: each leaves focus in the field with its text selected, so the next name replaces it.
    await tabTo(page, cardName(page))
    await addByKeyboard(page, 'sol ring', /^Sol Ring · SLD #\S+\s+\(\d+ prints\)\s+Not Owned$/u)
    await expect(logRows(page)).toHaveCount(1)
    await expect(cardName(page)).toBeFocused()
    await addByKeyboard(page, 'dark ritual', /^Dark Ritual · SLD #/u)
    await expect(logRows(page)).toHaveCount(2)
    await addByKeyboard(page, 'swords', /^Swords to Plowshares · SLD #/u)
    await expect(logRows(page)).toHaveCount(3)
    await expect(logRows(page).nth(0)).toContainText(/^Swords to Plowshares · SLD #\S+ · Foil · Light Played\s*Now 1 owned/u)
    await expect(logRows(page).nth(1)).toContainText(/^Dark Ritual · SLD #\S+ · Foil · Light Played/u)
    await expect(logRows(page).nth(2)).toContainText(/^Sol Ring · SLD #\S+ · Foil · Light Played/u)
    await expect(page.locator('.log-summary')).toHaveText('3 copies added')

    // Undo the Dark Ritual row by keyboard: the row reads Removed, and focus returns to the field.
    await tabTo(page, logRows(page).nth(1).getByRole('button', { name: /^Undo Dark Ritual SLD #/u }))
    await page.keyboard.press('Enter')
    await expect(logRows(page).nth(1)).toHaveText(/^Dark Ritual · SLD #\S+\s*Removed$/u)
    await expect(cardName(page)).toBeFocused()
    await expect(page.locator('.log-summary')).toHaveText('2 copies added')

    // A reload keeps the settings and starts an empty log; the two kept copies are in the collection.
    await page.reload()
    await expect(page.getByRole('radio', { name: 'Foil' })).toBeChecked()
    await expect(page.getByRole('combobox', { name: 'Condition' })).toHaveValue('light_played')
    await expect(page.getByRole('combobox', { name: 'Set' })).toHaveValue('SLD')
    await expect(page.getByRole('region', { name: 'Added This Visit' })).toContainText('Nothing added yet.')
    await page.goto(freshAt('/cards'))
    await expect(rowNames(page)).toHaveText(['Sol Ring', 'Swords to Plowshares'])
  })
})
