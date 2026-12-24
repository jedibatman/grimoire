import type { Page } from '@playwright/test'

import { appAnnouncer, collectionStatus, createManualCard, manaBoxExport } from './support/collection'
import {
  boltCardId,
  boltFeaturedPrintId,
  catalogStatus,
  collectionFixture,
  expect,
  noticeStack,
  server,
  signIn,
  signOut,
  storedSession,
  test,
  uniqueEmail,
} from './support/fixtures'

// Collection journeys (design Decision 9). The seeded fixture users sign in by their known
// addresses, once per project through a stored session, and only read; every journey that
// changes data signs in as a fresh `uniqueEmail` user and makes its own rows, so the viewport
// projects and the accessibility matrix see the same fixture. Fresh users sign in on the
// `accounts` server (catalog and collection available, raised access-request limit), so their
// burst of sign-ins never meets the per-client limit of `available`.

const { groups } = collectionFixture
/** A Lightning Bolt print that advertises nonfoil only: 30th Anniversary Edition #157. */
const nonfoilBoltPrintId = '54be73dd-cb3b-411b-8f48-d12ca5183dee'

function at(path: string): string {
  return new URL(path, server('available')).href
}

function freshAt(path: string): string {
  return new URL(path, server('accounts')).href
}

function rowLink(page: Page, name: string) {
  return page.getByRole('list').getByRole('link', { name, exact: true })
}

test.describe('collection, seeded fixture owner (read only)', () => {
  test.use({ catalogServer: 'available', catalogAccount: 'collection-owner' })

  test('list, sort, detail, refresh, and the delete dialog opened and cancelled', async ({ page }) => {
    await page.goto(at('/'))
    await page.getByRole('navigation', { name: 'Primary Navigation' }).getByRole('link', { name: 'Collection' }).click()
    await expect(page).toHaveURL(/\/cards$/u)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Collection')
    for (const name of ['Lightning Bolt', 'Fire // Ice', 'Counterspell', 'Pikachu', 'Wastes']) {
      await expect(rowLink(page, name)).toBeVisible()
    }
    await expect(page.getByText('3 copies')).toBeVisible()
    await expect(page.getByText('Need finish')).toBeVisible()

    // Sort is a radio group and a history replace; a refresh keeps it.
    await page.getByRole('radio', { name: 'Highest value' }).check()
    await expect(page).toHaveURL(/\/cards\?sort=value_desc$/u)
    await expect(collectionStatus(page)).toHaveText(/highest value first\.$/u)
    await page.reload()
    await expect(page.getByRole('radio', { name: 'Highest value' })).toBeChecked()
    await page.getByRole('radio', { name: 'Name' }).check()
    await expect(page).toHaveURL(/\/cards$/u)

    // The three-copy group names its copy count; Cancel and Escape return focus and delete nothing.
    const remove = page.getByRole('button', { name: 'Delete Wastes' })
    await remove.click()
    const dialog = page.getByRole('dialog', { name: 'Delete all 3 copies of Wastes?' })
    await expect(dialog).toBeVisible()
    await dialog.getByRole('button', { name: 'Cancel' }).click()
    await expect(dialog).toBeHidden()
    await expect(remove).toBeFocused()
    await remove.press('Enter')
    await expect(dialog).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(dialog).toBeHidden()
    await expect(remove).toBeFocused()
    await page.reload()
    await expect(page.getByText('3 copies')).toBeVisible()

    // Detail, refreshed directly.
    await rowLink(page, 'Lightning Bolt').click()
    await expect(page).toHaveURL(new RegExp(`/cards/${groups.catalogBacked}$`, 'u'))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Lightning Bolt')
    await page.reload()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Lightning Bolt')
    await expect(page.getByRole('link', { name: 'Catalog details' })).toHaveAttribute('href', `/catalog/mtg/cards/${boltCardId}`)
    await expect(page.getByRole('link', { name: 'Edit card' })).toHaveAttribute(
      'href',
      `/cards/${groups.catalogBacked}/edit?return_to=show`,
    )
  })

  test('an unknown finish stays selectable and a print-less MTG group re-identifies', async ({ page }) => {
    await page.goto(at(`/cards/${groups.unknownFinish}/edit`))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Edit Card')
    const finish = page.getByRole('combobox', { name: 'Finish' })
    await expect(finish).toHaveValue('unknown')
    await expect(finish.getByRole('option', { name: 'Unknown', exact: true })).toHaveCount(1)

    // The print-less group goes back to the catalog with its name and the group to return to.
    await page.goto(at(`/cards/${groups.printlessMtg}/edit?return_to=show`))
    await expect(page).toHaveURL(
      new RegExp(`/catalog/mtg/cards\\?q=Counterspell&return_to_card_id=${groups.printlessMtg}&return_to=show$`, 'u'),
    )
    await expect(page.getByText('Select the matching printing to continue editing that MTG collection entry.')).toBeVisible()
    await expect(appAnnouncer(page)).toHaveText('Select the matching print before editing that MTG entry.')
    await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards? for “Counterspell” on page 1\.$/u)

    // The context survives the catalog's canonicalization and every catalog link.
    const result = page.getByRole('region', { name: 'Catalog results' }).getByRole('link', { name: 'Counterspell', exact: true })
    await expect(result).toHaveAttribute('href', new RegExp(`return_to_card_id=${groups.printlessMtg}`, 'u'))
    await result.click()
    await expect(page).toHaveURL(new RegExp(`return_to_card_id=${groups.printlessMtg}`, 'u'))
    const back = page.getByRole('link', { name: 'Add this print' })
    await expect(back).toHaveAttribute('href', new RegExp(`^/cards/${groups.printlessMtg}/edit\\?catalog_print_id=[0-9a-f-]{36}&return_to=show$`, 'u'))
    await page.reload()
    await expect(back).toBeVisible()
    expect(await page.locator('a[href*="add_print"]').count()).toBe(0)
  })
})

test.describe('collection, second fixture user (read only)', () => {
  // Only this test uses the second user's stored session, and it ends that session.
  test.use({ catalogServer: 'available', catalogAccount: 'collection-other' })

  test('two users: the second fixture user cannot read or edit the first user’s group', async ({ browser, page }, testInfo) => {
    for (const path of [`/cards/${groups.catalogBacked}`, `/cards/${groups.catalogBacked}/edit`]) {
      await page.goto(at(path))
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Card Not Found')
      await expect(page.getByRole('link', { name: 'Back To Collection' }).first()).toHaveAttribute('href', '/cards')
    }
    await page.goto(at('/cards'))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Collection')
    await expect(collectionStatus(page)).not.toHaveText('Loading collection…')
    await expect(rowLink(page, 'Lightning Bolt')).toHaveCount(0)

    // Sign-out lands on the sign-in page and says so.
    await signOut(page)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Sign In Or Create Your Account')
    await expect(appAnnouncer(page)).toHaveText('You are signed out.')

    // The first user's rows are unchanged, read through the owner's stored session in a context
    // of its own (another mailed sign-in to the owner would spend the per-address mail limit).
    const ownerContext = await browser.newContext({
      storageState: await storedSession(browser, testInfo.project.name, 'available', 'collection-owner'),
    })
    try {
      const ownerPage = await ownerContext.newPage()
      await ownerPage.goto(at(`/cards/${groups.catalogBacked}`))
      await expect(ownerPage.getByRole('heading', { level: 1 })).toHaveText('Lightning Bolt')
      await ownerPage.goto(at('/cards'))
      await expect(ownerPage.getByText('3 copies')).toBeVisible()
      await expect(rowLink(ownerPage, 'Lightning Bolt')).toBeVisible()
    } finally {
      await ownerContext.close()
    }
  })
})

test.describe('collection, fresh users (data-changing)', () => {
  test('manual create with an error summary, edit, and delete with focus on the fallback', async ({ page }) => {
    await signIn(page, server('accounts'), { email: uniqueEmail('collection-manual') })
    await page.goto(freshAt('/cards'))
    await expect(page.getByRole('heading', { level: 2, name: 'No Cards Yet' })).toBeVisible()

    await page.getByRole('link', { name: /Manual add/u }).click()
    await expect(page).toHaveURL(/\/cards\/new\?game=other&acquisition_context=manual$/u)
    await page.reload()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('New Card')

    // The server refuses a blank name; the summary takes focus and links to the field.
    await page.getByRole('button', { name: 'Save Card' }).click()
    const summary = page.getByRole('group', { name: 'Card Not Saved' })
    await expect(summary).toBeFocused()
    await summary.getByRole('link', { name: /^Card name:/u }).click()
    await expect(page.getByRole('textbox', { name: 'Card name' })).toBeFocused()
    await expect(page.getByRole('textbox', { name: 'Card name' })).toHaveAttribute('aria-invalid', 'true')

    await page.getByRole('combobox', { name: 'Game' }).selectOption('pokemon')
    await page.getByRole('textbox', { name: 'Card name' }).fill('Pikachu Proxy')
    await page.getByRole('combobox', { name: 'Finish' }).selectOption('nonfoil')
    await page.getByRole('button', { name: 'Save Card' }).click()
    await expect(page).toHaveURL(/\/cards$/u)
    await expect(appAnnouncer(page)).toHaveText('Card created successfully. View Card is available in Notices.')
    await expect(noticeStack(page)).toContainText('Card created successfully.')

    // The notice's link opens the new card, with focus on its heading.
    await noticeStack(page).getByRole('link', { name: 'View Card' }).click()
    await expect(page).toHaveURL(/\/cards\/[0-9a-f-]{36}$/u)
    await expect(page.getByRole('heading', { level: 1, name: 'Pikachu Proxy' })).toBeFocused()
    await expect(noticeStack(page)).toHaveCount(0)
    await createManualCard(page, server('accounts'), 'Zubat Proxy')

    // Edit from the detail page returns there.
    await rowLink(page, 'Pikachu Proxy').click()
    await page.getByRole('link', { name: 'Edit card' }).click()
    await expect(page).toHaveURL(/\/edit\?return_to=show$/u)
    await page.reload()
    await page.getByRole('spinbutton', { name: 'Quantity' }).fill('2')
    await page.getByRole('textbox', { name: 'Notes' }).fill('Sleeved')
    await page.getByRole('button', { name: 'Save Card' }).click()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Pikachu Proxy')
    await expect(appAnnouncer(page)).toHaveText('Card updated successfully.')
    await expect(noticeStack(page)).toContainText('Card updated successfully.')
    await expect(page.getByText('Sleeved')).toBeVisible()

    // A confirmed delete closes the dialog, refetches, and moves focus to the next row.
    await page.goto(freshAt('/cards'))
    await page.getByRole('button', { name: 'Delete Pikachu Proxy' }).focus()
    await page.keyboard.press('Enter')
    const dialog = page.getByRole('dialog', { name: 'Delete all 2 copies of Pikachu Proxy?' })
    await expect(dialog).toBeVisible()
    await dialog.getByRole('button', { name: 'Confirm Delete' }).focus()
    await page.keyboard.press('Enter')
    await expect(dialog).toBeHidden()
    await expect(rowLink(page, 'Pikachu Proxy')).toHaveCount(0)
    await expect(rowLink(page, 'Zubat Proxy')).toBeFocused()
    await expect(appAnnouncer(page)).toHaveText('Deleted 2 copies of Pikachu Proxy.')
    await expect(noticeStack(page)).toContainText('Deleted 2 copies of Pikachu Proxy.')
  })

  test('import: upload a ManaBox export, preview it, save, and see the groups', async ({ page }) => {
    await signIn(page, server('accounts'), { email: uniqueEmail('collection-import') })
    await page.goto(freshAt('/cards'))
    await expect(page.getByRole('heading', { level: 2, name: 'No Cards Yet' })).toBeVisible()
    await page.getByRole('region', { name: 'Add cards' }).getByRole('link', { name: /^Import And Export/u }).click()
    await expect(page).toHaveURL(/\/cards\/import-export$/u)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Import And Export')
    await expect(page.getByRole('group', { name: 'Import from' }).getByRole('radio', { name: 'ManaBox CSV' })).toBeChecked()

    await page.getByLabel('ManaBox CSV export').setInputFiles(manaBoxExport)
    const heading = page.getByRole('heading', { level: 3, name: 'Import Preview Ready' })
    await expect(heading).toBeFocused()
    await expect(page.getByText(/Save will skip 1 row\./u)).toBeVisible()
    const rows = page.getByRole('table', { name: 'Rows. Showing rows 1 to 3 of 3.' })
    await expect(rows.getByRole('row')).toHaveCount(4)
    await expect(rows.getByRole('rowheader', { name: 'Fire // Ice' })).toBeVisible()
    await expect(page.getByRole('list', { name: 'Issues' })).toContainText('Line 4, Print not found')

    // Nothing is saved before Save: the list in another tab is still empty.
    const other = await page.context().newPage()
    await other.goto(freshAt('/cards'))
    await expect(other.getByRole('heading', { level: 2, name: 'No Cards Yet' })).toBeVisible()
    await other.close()

    await page.getByRole('button', { name: 'Save', exact: true }).click()
    await expect(page).toHaveURL(/\/cards$/u)
    await expect(appAnnouncer(page)).toHaveText('Imported 5 copies into 2 entries and skipped 1 row.')
    await expect(noticeStack(page)).toContainText('Imported 5 copies into 2 entries and skipped 1 row.')
    await expect(rowLink(page, 'Lightning Bolt')).toBeVisible()
    await expect(rowLink(page, 'Fire // Ice')).toBeVisible()
    await expect(page.getByText('2 copies')).toBeVisible()
    await expect(page.getByText('3 copies')).toBeVisible()
  })

  test('catalog create from the dialog the address opens; a reload keeps it and no link reopens it', async ({ page }) => {
    await signIn(page, server('accounts'), { email: uniqueEmail('collection-catalog') })
    await page.goto(freshAt(`/catalog/mtg/cards/${boltCardId}`))

    const action = page.getByRole('button', { name: 'Add this print' })
    await action.focus()
    await page.keyboard.press('Enter')
    await expect(page).toHaveURL(new RegExp(`\\?add_print=true&catalog_print_id=${boltFeaturedPrintId}$`, 'u'))
    const dialog = page.getByRole('dialog', { name: 'Lightning Bolt' })
    await expect(dialog).toBeVisible()
    expect(await page.evaluate(() => document.activeElement?.closest('dialog') !== null)).toBe(true)

    // Escape removes both keys and returns focus to the action.
    await page.keyboard.press('Escape')
    await expect(dialog).toBeHidden()
    await expect(page).toHaveURL(new RegExp(`/catalog/mtg/cards/${boltCardId}$`, 'u'))
    await expect(action).toBeFocused()

    await action.click()
    await expect(page).toHaveURL(/\?add_print=true&catalog_print_id=/u)
    await page.reload()
    await expect(dialog).toBeVisible()
    await dialog.getByRole('radio', { name: 'Foil', exact: true }).check()
    await dialog.getByRole('spinbutton', { name: 'Quantity' }).fill('2')
    await dialog.getByRole('button', { name: 'Save Card' }).click()
    await expect(dialog).toBeHidden()
    await expect(appAnnouncer(page)).toHaveText('Card created successfully. View In Collection is available in Notices.')
    await expect(noticeStack(page)).toContainText('Card created successfully.')
    await expect(page).toHaveURL(new RegExp(`/catalog/mtg/cards/${boltCardId}$`, 'u'))
    expect(await page.locator('a[href*="add_print"], a[href*="catalog_print_id"]').count()).toBe(0)

    // The notice's link opens the new entry, with focus on its heading.
    await noticeStack(page).getByRole('link', { name: 'View In Collection' }).click()
    await expect(page).toHaveURL(/\/cards\/[0-9a-f-]{36}$/u)
    await expect(page.getByRole('heading', { level: 1 })).toBeFocused()
    await expect(noticeStack(page)).toHaveCount(0)

    await page.goto(freshAt('/cards'))
    await expect(rowLink(page, 'Lightning Bolt')).toBeVisible()
    await expect(page.getByText('2 copies')).toBeVisible()
  })

  test('pack add: choose the opened set, then save and add another back to the filtered search', async ({ page }) => {
    await signIn(page, server('accounts'), { email: uniqueEmail('collection-pack') })
    await page.goto(freshAt('/cards'))
    await page.getByRole('link', { name: /Pack add/u }).click()
    await expect(page).toHaveURL(/\/catalog\/mtg\/cards\?acquisition_context=pack$/u)
    await expect(
      page.getByText('Choose the opened set to narrow the pack-add search before selecting the exact print.'),
    ).toBeVisible()
    await expect(catalogStatus(page)).toHaveText('Choose the opened set to see results.')

    await page.getByRole('combobox', { name: 'Opened set' }).selectOption('TLE')
    await expect(page).toHaveURL(/sets%5B%5D=TLE|sets\[\]=TLE/u)
    await page.getByRole('searchbox', { name: 'Search card names' }).fill('Lightning Bolt')
    await page.getByRole('button', { name: 'Search' }).click()
    await page
      .getByRole('region', { name: 'Catalog results' })
      .getByRole('link', { name: 'Lightning Bolt', exact: true })
      .click()
    await expect(page).toHaveURL(/acquisition_context=pack/u)

    await page.getByRole('button', { name: 'Add this pack card' }).click()
    const dialog = page.getByRole('dialog', { name: 'Lightning Bolt' })
    await dialog.getByRole('button', { name: 'Save and add another' }).click()
    await expect(appAnnouncer(page)).toHaveText('Card created successfully. View In Collection is available in Notices.')
    await expect(noticeStack(page)).toContainText('Card created successfully.')
    // Back on the list: the opened set kept, the typed query cleared.
    await expect(page).toHaveURL(/\/catalog\/mtg\/cards\?/u)
    const url = new URL(page.url())
    expect(url.searchParams.getAll('sets[]')).toEqual(['TLE'])
    expect(url.searchParams.get('acquisition_context')).toBe('pack')
    expect(url.searchParams.get('q')).toBeNull()
    await expect(page.getByRole('searchbox', { name: 'Search card names' })).toHaveValue('')
  })

  test('a print change while editing keeps quantity, condition, and notes (OD-1)', async ({ page }) => {
    await signIn(page, server('accounts'), { email: uniqueEmail('collection-print-change') })
    await page.goto(freshAt(`/catalog/mtg/cards/${boltCardId}?add_print=true&catalog_print_id=${boltFeaturedPrintId}`))
    const dialog = page.getByRole('dialog', { name: 'Lightning Bolt' })
    await dialog.getByRole('radio', { name: 'Foil', exact: true }).check()
    await dialog.getByRole('spinbutton', { name: 'Quantity' }).fill('3')
    await dialog.getByRole('combobox', { name: 'Condition' }).selectOption('light_played')
    await dialog.getByRole('textbox', { name: 'Notes' }).fill('Binder page 4')
    await dialog.getByRole('button', { name: 'Save Card' }).click()
    await expect(dialog).toBeHidden()

    await page.goto(freshAt('/cards'))
    await page.getByRole('link', { name: 'Edit Lightning Bolt' }).click()
    // The edit route is lazy: the address changes only once its chunk has loaded.
    await expect(page).toHaveURL(/\/cards\/[0-9a-f-]{36}\/edit/u)
    const changePrinting = page.getByRole('link', { name: 'Change printing' })
    const editUrl = new URL(page.url())
    const groupId = /\/cards\/([0-9a-f-]{36})\/edit/u.exec(editUrl.pathname)?.[1] ?? ''
    await changePrinting.click()
    await expect(page.getByText('Select the matching printing to continue editing that MTG collection entry.')).toBeVisible()

    // The 30th Anniversary print, which offers nonfoil only, with the return context.
    await page.goto(freshAt(`/catalog/mtg/prints/${nonfoilBoltPrintId}?return_to_card_id=${groupId}`))
    await page.getByRole('link', { name: 'Add this print' }).click()
    await expect(page).toHaveURL(new RegExp(`/cards/${groupId}/edit\\?catalog_print_id=${nonfoilBoltPrintId}$`, 'u'))
    await expect(page.getByRole('spinbutton', { name: 'Quantity' })).toHaveValue('3')
    await expect(page.getByRole('combobox', { name: 'Condition' })).toHaveValue('light_played')
    await expect(page.getByRole('textbox', { name: 'Notes' })).toHaveValue('Binder page 4')
    await expect(page.getByRole('combobox', { name: 'Finish' })).toHaveValue('nonfoil')

    await page.getByRole('button', { name: 'Save Card' }).click()
    await expect(page).toHaveURL(/\/cards$/u)
    await expect(appAnnouncer(page)).toHaveText('Card updated successfully.')
    await expect(noticeStack(page)).toContainText('Card updated successfully.')
    await expect(page.getByText('3 copies')).toBeVisible()
    await expect(page.getByText('Binder page 4')).toBeVisible()
  })
})
