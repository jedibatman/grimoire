import { randomUUID } from 'node:crypto'

import type { Page } from '@playwright/test'

import { appAnnouncer, collectionStatus } from './support/collection'
import { backupFile, focusInDialog, previewBackup, type BackupCopy } from './support/collectionImportExport'
import {
  dismissNotices,
  expect,
  expectVisibleFocus,
  noticeStack,
  primaryNavigation,
  server,
  signIn,
  test,
  uniqueEmail,
} from './support/fixtures'

// Collection edit journeys: the question before an edit removes copies, the notice after copies
// combine, and the way back to the same list and entry. Every journey signs in as a fresh
// `uniqueEmail` user on the `accounts` server and restores its own copies from a backup file.

test.describe.configure({ mode: 'parallel' })

const searchedList = '/cards?q=bolt&sort=value_desc'

function freshAt(path: string): string {
  return new URL(path, server('accounts')).href
}

/** One copy of a card added by hand. */
function manualCopy(name: string): BackupCopy {
  return {
    id: randomUUID(),
    game: 'other',
    name,
    set_code: null,
    collector_number: null,
    catalog_print_id: null,
    finish: 'nonfoil',
    condition: 'near_mint',
    notes: null,
    inserted_at: '2026-06-01T10:00:00Z',
    updated_at: '2026-06-01T10:00:00Z',
  }
}

/** One foil copy of Lightning Bolt STA #105, a print in the shared catalog read fixture. */
function boltCopy(condition: string, id: string = randomUUID()): BackupCopy {
  return {
    ...manualCopy('Lightning Bolt'),
    id,
    game: 'mtg',
    set_code: 'STA',
    collector_number: '105',
    catalog_print_id: 'b14fae63-2e82-49c1-8e62-d84a65f27479',
    finish: 'foil',
    condition,
  }
}

/** Signs in a fresh user who holds exactly `copies`, and ends on the plain list. */
async function signInWithCopies(page: Page, label: string, copies: BackupCopy[]): Promise<void> {
  await signIn(page, server('accounts'), { email: uniqueEmail(label) })
  await page.goto(freshAt('/cards/import-export'))
  await previewBackup(
    page,
    backupFile('edits.grimoirebackup', {
      format: 'grimoire-collection-backup',
      version: 1,
      exported_at: '2026-12-01T09:30:00Z',
      source: 'web',
      copies,
    }),
  )
  await page.getByRole('button', { name: 'Merge Into Collection' }).click()
  await expect(page).toHaveURL(freshAt('/cards'))
  await expect(page.getByRole('heading', { level: 2, name: 'Your Cards' })).toBeVisible()
}

/** Every request that changes the collection from now on, as method and `card` body. */
function recordWrites(page: Page): { method: string; card: Record<string, unknown> }[] {
  const writes: { method: string; card: Record<string, unknown> }[] = []
  page.on('request', (request) => {
    if (request.method() !== 'GET' && new URL(request.url()).pathname.startsWith('/app-api/collection/')) {
      writes.push({ method: request.method(), card: (request.postDataJSON() as { card: Record<string, unknown> }).card })
    }
  })
  return writes
}

function entries(page: Page) {
  return page.locator('.card-row')
}

function entryLink(page: Page, name: string) {
  return page.locator('.card-row-name').getByRole('link', { name, exact: true })
}

function quantity(page: Page) {
  return page.getByRole('spinbutton', { name: 'Quantity' })
}

function condition(page: Page) {
  return page.getByRole('combobox', { name: 'Condition' })
}

function notes(page: Page) {
  return page.getByRole('textbox', { name: 'Notes' })
}

function save(page: Page) {
  return page.getByRole('button', { name: 'Save Card' })
}

/** Opens the edit form from the list, where the page starts at its top. */
async function openEdit(page: Page, name: string): Promise<void> {
  await page.getByRole('link', { name: `Edit ${name}`, exact: true }).click()
  await expect(page).toHaveURL(/\/cards\/[0-9a-f-]{36}\/edit$/u)
  await expect(quantity(page)).toBeVisible()
}

/** Opens the card page from the list, then its edit form. */
async function openEditByCardPage(page: Page, name: string): Promise<void> {
  await entryLink(page, name).click()
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(name)
  await page.getByRole('link', { name: 'Edit card' }).click()
  await expect(page).toHaveURL(/\/cards\/[0-9a-f-]{36}\/edit\?return_to=show$/u)
  await expect(quantity(page)).toBeVisible()
}

/** The entry's link has focus with its ring showing, and is wholly in view with nothing over it. */
async function expectEntryFocused(page: Page, name: string): Promise<void> {
  const link = entryLink(page, name)
  await expectVisibleFocus(link)
  await expect(link).toBeInViewport({ ratio: 1 })
  expect(
    await link.evaluate((element) => {
      const box = element.getBoundingClientRect()
      return element.contains(document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2))
    }),
    `${name} is covered`,
  ).toBe(true)
}

/** The page shows the searched, value-sorted list again, scrolled to the entry that was left. */
async function expectReturned(page: Page, name: string): Promise<void> {
  await expect(page).toHaveURL(freshAt(searchedList))
  await expectEntryFocused(page, name)
  expect(await page.evaluate(() => window.scrollY)).toBeGreaterThan(0)
  await expect(page.getByRole('searchbox', { name: 'Search Your Collection' })).toHaveValue('bolt')
  await expect(page.getByRole('radio', { name: 'Highest value' })).toBeChecked()
}

/** A fresh user on a searched, value-sorted list several screens long. */
async function openSearchedList(page: Page, label: string): Promise<void> {
  const proxies = Array.from({ length: 24 }, (_, index) => manualCopy(`Bolt Proxy ${String(index + 1).padStart(2, '0')}`))
  await signInWithCopies(page, label, [manualCopy('Abra Proxy'), ...proxies, boltCopy('near_mint')])
  await page.getByRole('searchbox', { name: 'Search Your Collection' }).fill('bolt')
  await expect(page).toHaveURL(freshAt('/cards?q=bolt'))
  await page.getByRole('radio', { name: 'Highest value' }).check()
  await expect(page).toHaveURL(freshAt(searchedList))
  await expect(collectionStatus(page)).toHaveText('25 of 26 entries match “bolt”, highest value first.')
  // The one entry with a price leads, so the order is by value and not by name.
  await expect(entries(page).first()).toContainText('Lightning Bolt')
}

/**
 * Runs `open`, which leads to the list, and waits until the list has its fresh answer. The list
 * shows from cache first and moves focus only after that answer, so an earlier check proves nothing.
 */
async function openListAndSettle(page: Page, open: () => Promise<unknown>): Promise<void> {
  const answer = page.waitForResponse((response) => new URL(response.url()).pathname === '/app-api/collection/cards')
  await open()
  await (await answer).finished()
  await page.evaluate(
    () => new Promise<void>((resolve) => requestAnimationFrame(() => requestAnimationFrame(() => resolve()))),
  )
}

test('an edit that would remove copies asks first; Escape and Keep Editing lose nothing and send nothing', async ({ page }) => {
  await signInWithCopies(page, 'edit-remove', [boltCopy('near_mint'), boltCopy('near_mint'), boltCopy('near_mint')])
  await openEdit(page, 'Lightning Bolt')
  await expect(page.getByText('Changes here apply to all 3 copies.')).toBeVisible()

  const writes = recordWrites(page)
  const dialog = page.getByRole('dialog', { name: 'Remove 2 of 3 copies of Lightning Bolt?' })
  const expectFormKept = async () => {
    await expect(dialog).toBeHidden()
    await expect(quantity(page)).toHaveValue('1')
    await expect(condition(page)).toHaveValue('damaged')
    await expect(notes(page)).toHaveValue('Water stain')
    expect(writes).toEqual([])
  }
  await condition(page).selectOption('damaged')
  await notes(page).fill('Water stain')
  await quantity(page).fill('1')

  // Enter in a field asks too. Focus is in the dialog, and Escape gives it back to the field.
  await quantity(page).press('Enter')
  await expect(dialog).toBeVisible()
  await expect(dialog).toHaveAccessibleDescription(
    '1 copy stays, with the details on this form. The other 2 are removed, not kept as they were. This cannot be undone.',
  )
  expect(await focusInDialog(page)).toBe(true)
  await page.keyboard.press('Escape')
  await expectFormKept()
  await expectVisibleFocus(quantity(page))

  // From the button: Escape, then Keep Editing, each back to the button.
  await save(page).click()
  await expect(dialog).toBeVisible()
  await page.keyboard.press('Escape')
  await expectFormKept()
  await expectVisibleFocus(save(page))
  await save(page).click()
  await dialog.getByRole('button', { name: 'Keep Editing' }).click()
  await expectFormKept()
  await expectVisibleFocus(save(page))

  await save(page).click()
  await dialog.getByRole('button', { name: 'Remove 2 Copies' }).click()
  await expect(page).toHaveURL(freshAt('/cards'))
  await expect(appAnnouncer(page)).toHaveText('Updated Lightning Bolt and removed 2 copies.')
  await expect(noticeStack(page)).toContainText('Updated Lightning Bolt and removed 2 copies.')
  expect(writes).toEqual([
    { method: 'PATCH', card: expect.objectContaining({ quantity: 1, condition: 'damaged', notes: 'Water stain' }) as unknown },
  ])

  await page.reload()
  await expect(entries(page)).toHaveCount(1)
  await expect(entries(page)).toContainText('1 copy')
  await expect(entries(page)).toContainText('Damaged')
  await expect(entries(page)).toContainText('Water stain')
})

test('a condition change that joins another entry combines them, says so, and returns to the one entry', async ({ page }) => {
  // The list names an entry by its lowest copy id, so the joined entry takes the other one's id.
  const joined = randomUUID().replace(/^./u, '0')
  const edited = [randomUUID().replace(/^./u, 'e'), randomUUID().replace(/^./u, 'f')]
  await signInWithCopies(page, 'edit-combine', [
    boltCopy('light_played', joined),
    ...edited.map((id) => boltCopy('near_mint', id)),
  ])
  await expect(entries(page)).toHaveCount(2)
  const writes = recordWrites(page)

  await entries(page).filter({ hasText: '2 copies' }).getByRole('link', { name: 'Edit Lightning Bolt' }).click()
  await expect(page).toHaveURL(/\/edit$/u)
  await condition(page).selectOption('light_played')
  await save(page).click()

  // No dialog: nothing is removed.
  await expect(page).toHaveURL(freshAt('/cards'))
  const message = 'Updated Lightning Bolt. Combined with 1 matching copy you already had, for 3 copies in all.'
  await expect(appAnnouncer(page)).toHaveText(message)
  await expect(noticeStack(page)).toContainText(message)
  expect(writes).toEqual([
    { method: 'PATCH', card: expect.objectContaining({ quantity: 2, condition: 'light_played' }) as unknown },
  ])
  await expect(entries(page)).toHaveCount(1)
  await expect(entries(page)).toContainText('3 copies')
  await expect(entryLink(page, 'Lightning Bolt')).toHaveAttribute('href', `/cards/${joined}`)
  await expectEntryFocused(page, 'Lightning Bolt')
})

test('an edit from a long searched list returns to the same entry, saved and cancelled', async ({ page }) => {
  await openSearchedList(page, 'edit-return')
  const name = 'Bolt Proxy 17'
  const entry = entries(page).filter({ hasText: name })
  const writes = recordWrites(page)

  await openEdit(page, name)
  await notes(page).fill('Box 4')
  await save(page).click()
  await expectReturned(page, name)
  await expect(entry).toContainText('Box 4')
  // On a phone, this notice stacked on the import's would lie over Cancel at the end of the next form.
  await dismissNotices(page)

  await openEdit(page, name)
  await notes(page).fill('Never saved')
  await page.getByRole('link', { name: 'Cancel' }).click()
  await expectReturned(page, name)
  await expect(entry).toContainText('Box 4')
  expect(writes).toHaveLength(1)
})

test('an edit by way of the card page returns to the same entry, saved and cancelled', async ({ page }) => {
  await openSearchedList(page, 'edit-return-card')
  const name = 'Bolt Proxy 17'
  const entry = entries(page).filter({ hasText: name })
  const writes = recordWrites(page)
  const back = page.getByRole('link', { name: 'Back To Collection' })

  await openEditByCardPage(page, name)
  await notes(page).fill('Box 4')
  await save(page).click()
  await expect(page).toHaveURL(/\/cards\/[0-9a-f-]{36}$/u)
  await expect(page.getByText('Box 4')).toBeVisible()
  await back.click()
  await expectReturned(page, name)
  await expect(entry).toContainText('Box 4')
  // On a phone, this notice stacked on the import's would lie over Cancel at the end of the next form.
  await dismissNotices(page)

  await openEditByCardPage(page, name)
  await notes(page).fill('Never saved')
  await page.getByRole('link', { name: 'Cancel' }).click()
  await expect(page).toHaveURL(/\/cards\/[0-9a-f-]{36}$/u)
  await back.click()
  await expectReturned(page, name)
  await expect(entry).toContainText('Box 4')
  expect(writes).toHaveLength(1)
})

test('browser Back and the Collection link open the list as any page change does', async ({ page }) => {
  await openSearchedList(page, 'edit-history')
  const heading = page.getByRole('heading', { level: 1 })
  await openEdit(page, 'Bolt Proxy 17')
  await page.getByRole('link', { name: 'Cancel' }).click()
  await expectReturned(page, 'Bolt Proxy 17')

  // Back after a return: the searched list where it was scrolled to, focus on the heading. A wrong
  // return would center the entry, so it is left off center.
  await entryLink(page, 'Bolt Proxy 21').scrollIntoViewIfNeeded()
  await page.evaluate(() => window.scrollBy(0, -120))
  const left = await page.evaluate(() => window.scrollY)
  await entryLink(page, 'Bolt Proxy 21').click()
  await expect(heading).toHaveText('Bolt Proxy 21')
  await openListAndSettle(page, () => page.goBack())
  await expect(page).toHaveURL(freshAt(searchedList))
  await expect(heading).toHaveText('Collection')
  await expect(heading).toBeFocused()
  await expect.poll(() => page.evaluate((top) => Math.abs(window.scrollY - top), left)).toBeLessThanOrEqual(1)

  // The primary link opens the plain list at its top.
  await entryLink(page, 'Bolt Proxy 21').click()
  await expect(heading).toHaveText('Bolt Proxy 21')
  await openListAndSettle(page, () => primaryNavigation(page).getByRole('link', { name: 'Collection' }).click())
  await expect(page).toHaveURL(freshAt('/cards'))
  await expect(collectionStatus(page)).toHaveText('Showing 26 entries, by name.')
  await expect(heading).toBeFocused()
  expect(await page.evaluate(() => window.scrollY)).toBe(0)
})
