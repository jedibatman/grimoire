import type { BrowserContext, Locator, Page } from '@playwright/test'

import { createManualCard } from './support/collection'
import {
  accountMarkerPattern,
  accountMarkers,
  backupDialog,
  backupFile,
  backupFileInput,
  backupMode,
  backupPreview,
  contractBackup,
  csvObjects,
  downloadFrom,
  downloadText,
  exportFormat,
  exportSummary,
  expectPageAccessible,
  focusInDialog,
  importFormat,
  manaBoxExportHeader,
  noAccountGroup,
  parseCsv,
  previewBackup,
  type BackupDocument,
} from './support/collectionImportExport'
import {
  collectionFixture,
  dismissNotices,
  expect,
  expectVisibleFocus,
  noticeStack,
  server,
  signIn,
  tabTo,
  test,
  uniqueEmail,
} from './support/fixtures'

// Import And Export journeys (design, Frontend). The seeded collection fixture owner only reads:
// downloads, previews, and the redirect. Every journey that saves signs in as a fresh
// `uniqueEmail` user on the `accounts` server and makes its own copies. Each state also runs axe
// and the keyboard checks, at both viewport projects.

test.describe.configure({ mode: 'parallel' })

const otherAccountMergeNote =
  'This backup came from another Grimoire account, so its copies will be added as new copies. Merging it again will add them again. If it is your own backup from an older account, Replace makes your collection match it instead.'
const addedAsNewMergeNote = 'Every copy in this backup will be added as a new copy. Merging it again will add them again.'
const staleBackupMessage =
  'Your collection or the catalog changed since the preview. Choose the file again to see a fresh preview.'
const newerVersionMessage = 'This backup was made by a newer version of Grimoire. Update Grimoire, then try again.'

function at(path: string): string {
  return new URL(path, server('available')).href
}

function freshAt(path: string): string {
  return new URL(path, server('accounts')).href
}

/** Waits until the collection list shows exactly `names`, in any order. */
async function expectCollection(page: Page, names: readonly string[]): Promise<void> {
  const rows = page.locator('.card-row-name')
  await expect(rows).toHaveCount(names.length)
  expect((await rows.allTextContents()).map((name) => name.trim()).sort()).toEqual([...names].sort())
}

/** Checks the fresh user's list in a second tab, leaving this tab and its preview alone. */
async function expectCollectionElsewhere(context: BrowserContext, names: readonly string[]): Promise<void> {
  const other = await context.newPage()
  await other.goto(freshAt('/cards'))
  await expectCollection(other, names)
  await other.close()
}

/**
 * Opens the dialog from `save` by keyboard and checks it: focus moves inside, axe passes, Tab
 * stays inside with a visible ring, and Escape closes it and returns focus to `save`.
 */
async function checkDialog(page: Page, save: Locator, title: string, text: string): Promise<void> {
  await save.focus()
  await page.keyboard.press('Enter')
  const dialog = page.getByRole('dialog', { name: title })
  await expect(dialog).toBeVisible()
  await expect(dialog.locator('#backup-dialog-text')).toHaveText(text)
  expect(await focusInDialog(page)).toBe(true)
  await expectPageAccessible(page)
  await page.keyboard.press('Tab')
  await expectVisibleFocus(page.locator(':focus'))
  expect(await focusInDialog(page)).toBe(true)
  await page.keyboard.press('Escape')
  await expect(dialog).toBeHidden()
  await expectVisibleFocus(save)
}

test.describe('import and export, seeded fixture owner (read only)', () => {
  test.use({ catalogServer: 'available', catalogAccount: 'collection-owner' })

  test('download a backup of the seeded copies, then a ManaBox CSV with the left-out line, by keyboard', async ({ page }) => {
    await page.goto(at('/cards/import-export'))
    await expect(exportFormat(page, 'Grimoire backup')).toBeChecked()
    await expect(exportSummary(page).locator('p')).toHaveText(['7 copies go into this file.'])
    await expectPageAccessible(page)

    const backup = await downloadFrom(page, page.getByRole('link', { name: 'Download Backup' }))
    expect(backup.suggestedFilename()).toMatch(/^grimoire-\d{4}-\d{2}-\d{2}\.grimoirebackup$/u)
    const document = JSON.parse(await downloadText(backup)) as BackupDocument
    expect(document.format).toBe('grimoire-collection-backup')
    expect(document.version).toBe(1)
    expect(document.source).toBe('web')
    expect(document.exported_at).toMatch(/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$/u)
    expect(document.account).toMatch(accountMarkerPattern)
    expect(document.account).not.toBe(accountMarkers.otherOwner)
    expect(document.copies.map((copy) => [copy.id, copy.name])).toEqual([
      [collectionFixture.groups.catalogBacked, 'Lightning Bolt'],
      [collectionFixture.groups.unknownFinish, 'Fire // Ice'],
      [collectionFixture.groups.printlessMtg, 'Counterspell'],
      [collectionFixture.groups.manual, 'Pikachu'],
      [collectionFixture.groups.threeCopies, 'Wastes'],
      ['71000000-0000-4000-8000-000000000006', 'Wastes'],
      ['71000000-0000-4000-8000-000000000007', 'Wastes'],
    ])
    expect(document.copies[0]).toEqual({
      id: collectionFixture.groups.catalogBacked,
      game: 'mtg',
      name: 'Lightning Bolt',
      set_code: 'TLE',
      collector_number: '32',
      catalog_print_id: '6881d7c8-5bb7-4f8c-9f03-50fb1309d9c8',
      finish: 'foil',
      condition: 'near_mint',
      notes: null,
      inserted_at: '2026-02-01T12:00:01Z',
      updated_at: '2026-02-01T12:00:01Z',
    })

    // The export choice by keyboard: Tab from the heading to the checked radio, an arrow to
    // ManaBox CSV, Tab to the link, and Enter to download.
    await page.getByRole('heading', { level: 1 }).focus()
    await tabTo(page, exportFormat(page, 'Grimoire backup'))
    await page.keyboard.press('ArrowDown')
    await expect(exportFormat(page, 'ManaBox CSV')).toBeChecked()
    await expectVisibleFocus(exportFormat(page, 'ManaBox CSV'))
    await expect(exportSummary(page).locator('p')).toHaveText([
      '4 copies go into this file.',
      '3 copies are left out: 1 not Magic card, 1 without a catalog print, 1 with an unknown finish.',
    ])
    await expectPageAccessible(page)
    const link = page.getByRole('link', { name: 'Download ManaBox CSV' })
    await page.keyboard.press('Tab')
    await expectVisibleFocus(link)
    const started = page.waitForEvent('download')
    await page.keyboard.press('Enter')
    const csv = await started
    expect(csv.suggestedFilename()).toMatch(/^grimoire-manabox-\d{4}-\d{2}-\d{2}\.csv$/u)
    const records = parseCsv(await downloadText(csv))
    expect(records[0]).toEqual([...manaBoxExportHeader])
    const rows = csvObjects(records)
    expect(rows.map((row) => [row['Name'], row['Set code'], row['Collector number'], row['Foil'], row['Quantity']])).toEqual([
      ['Lightning Bolt', 'TLE', '32', 'foil', '1'],
      ['Wastes', 'FIN', '309', 'normal', '3'],
    ])
    expect(rows.map((row) => [row['Scryfall ID'], row['Condition'], row['Language'], row['Added']])).toEqual([
      ['6881d7c8-5bb7-4f8c-9f03-50fb1309d9c8', 'near_mint', 'en', '2026-02-01T12:00:01Z'],
      ['c61feafd-ef09-437c-a12c-fd7d6cb8c15a', 'near_mint', 'en', '2026-02-01T12:00:05Z'],
    ])
  })

  test('the empty page, then a backup naming no account: the No-Account choice, every option by keyboard', async ({ page }) => {
    await page.goto(at('/cards/import-export'))
    await expect(importFormat(page, 'ManaBox CSV')).toBeChecked()
    await expectPageAccessible(page)

    // The file type by keyboard: an arrow from the checked radio shows the backup controls.
    await page.getByRole('heading', { level: 1 }).focus()
    await tabTo(page, importFormat(page, 'ManaBox CSV'))
    await page.keyboard.press('ArrowDown')
    await expect(importFormat(page, 'Grimoire backup')).toBeChecked()
    await expectVisibleFocus(importFormat(page, 'Grimoire backup'))
    await expect(backupFileInput(page)).toBeVisible()
    await expect(noAccountGroup(page)).toHaveCount(0)
    await expectPageAccessible(page)

    // valid/minimal.grimoirebackup has no `account` member.
    await backupFileInput(page).setInputFiles(contractBackup('valid/minimal.grimoirebackup'))
    const preview = backupPreview(page)
    await expect(preview.locator('.backup-totals li')).toHaveText(['1 copy in the backup', '1 to add'])
    const choice = noAccountGroup(page)
    await expect(choice).toBeVisible()
    const modeBox = await page.getByRole('group', { name: 'How to restore' }).boundingBox()
    const choiceBox = await choice.boundingBox()
    expect(choiceBox?.y ?? 0).toBeGreaterThan(modeBox?.y ?? Number.POSITIVE_INFINITY)
    const match = choice.getByRole('radio', { name: 'Match copies by ID', exact: true })
    const asNew = choice.getByRole('radio', { name: 'Add every copy as new', exact: true })
    await expect(match).toBeChecked()
    await expect(preview.locator('.backup-note')).toHaveCount(0)
    await expectPageAccessible(page)

    // Each option by keyboard. A choice previews again, and focus comes back to its radio.
    await page.getByRole('heading', { level: 1 }).focus()
    await tabTo(page, backupMode(page, 'Merge'))
    await page.keyboard.press('ArrowDown')
    await expect(backupMode(page, 'Replace')).toBeChecked()
    await expect(preview.locator('.backup-totals li')).toHaveText(['1 copy in the backup', '1 to add', '7 to delete'])
    await expectVisibleFocus(backupMode(page, 'Replace'))
    await page.keyboard.press('ArrowUp')
    await expect(backupMode(page, 'Merge')).toBeChecked()
    await expect(preview.locator('.backup-totals li')).toHaveText(['1 copy in the backup', '1 to add'])
    await expectVisibleFocus(backupMode(page, 'Merge'))

    await page.keyboard.press('Tab')
    await expectVisibleFocus(match)
    await page.keyboard.press('ArrowDown')
    await expect(asNew).toBeChecked()
    await expect(preview.locator('.backup-note')).toHaveText(addedAsNewMergeNote)
    await expectVisibleFocus(asNew)
    await expectPageAccessible(page)
    await page.keyboard.press('ArrowUp')
    await expect(match).toBeChecked()
    await expect(preview.locator('.backup-note')).toHaveCount(0)
    await expectVisibleFocus(match)
  })

  test('a refused newer_version file shows its message', async ({ page }) => {
    await page.goto(at('/cards/import-export'))
    await previewBackup(page, contractBackup('invalid/version-2.grimoirebackup'))
    const refused = page.getByTestId('backup-refused')
    await expect(refused.getByRole('heading', { level: 3 })).toHaveText("This File Can't Be Restored")
    await expect(refused).toContainText(newerVersionMessage)
    await expect(backupPreview(page)).toHaveCount(0)
    await expectPageAccessible(page)
  })

  test('/cards/import lands on /cards/import-export', async ({ page }) => {
    await page.goto(at('/cards/import?from=bookmark#file'))
    await expect(page).toHaveURL(at('/cards/import-export'))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Import And Export')
  })
})

test.describe('import and export, fresh user', () => {
  test("merge another account's backup: the totals, the another-account dialog cancelled, then confirmed", async ({ page, context }) => {
    await signIn(page, server('accounts'), { email: uniqueEmail('backup-merge') })
    await createManualCard(page, server('accounts'), 'Merge Keep')
    await dismissNotices(page)
    await page.goto(freshAt('/cards/import-export'))

    // valid/other-account.grimoirebackup names accountMarkers.otherOwner.
    const file = contractBackup('valid/other-account.grimoirebackup')
    expect((JSON.parse(file.buffer.toString('utf8')) as BackupDocument).account).toBe(accountMarkers.otherOwner)
    await previewBackup(page, file)
    const preview = backupPreview(page)
    await expect(preview.locator('.backup-note')).toHaveText(otherAccountMergeNote)
    await expect(preview.locator('.backup-totals li')).toHaveText(['2 copies in the backup', '2 to add'])
    await expectPageAccessible(page)

    const save = preview.getByRole('button', { name: 'Merge Into Collection' })
    const title = 'Add copies from another account?'
    await checkDialog(
      page,
      save,
      title,
      'This backup came from another Grimoire account. 2 of its copies will be added as new copies, and merging this backup again will add them again.',
    )

    // Cancel leaves the list unchanged.
    await page.keyboard.press('Enter')
    const dialog = page.getByRole('dialog', { name: title })
    await dialog.getByRole('button', { name: 'Cancel' }).focus()
    await page.keyboard.press('Enter')
    await expect(dialog).toBeHidden()
    await expectVisibleFocus(save)
    await expectCollectionElsewhere(context, ['Merge Keep'])

    await page.keyboard.press('Enter')
    await dialog.getByRole('button', { name: 'Add 2 Copies' }).click()
    await expect(page).toHaveURL(freshAt('/cards'))
    await expect(noticeStack(page)).toContainText('Backup merged: 2 added, 0 updated.')
    await expectCollection(page, ['Account Card A', 'Account Card B', 'Merge Keep'])
  })

  test('replace with a file that deletes copies: the dialog cancelled, then confirmed', async ({ page, context }) => {
    await signIn(page, server('accounts'), { email: uniqueEmail('backup-replace') })
    await createManualCard(page, server('accounts'), 'Replace Keep')
    await createManualCard(page, server('accounts'), 'Replace Drop')
    await dismissNotices(page)
    await page.goto(freshAt('/cards/import-export'))

    // This user's own backup, less one copy.
    const own = JSON.parse(
      await downloadText(await downloadFrom(page, page.getByRole('link', { name: 'Download Backup' }))),
    ) as BackupDocument
    expect(own.copies.map((copy) => copy.name).sort()).toEqual(['Replace Drop', 'Replace Keep'])
    const file = backupFile('replace.grimoirebackup', {
      ...own,
      copies: own.copies.filter((copy) => copy.name !== 'Replace Drop'),
    })

    await importFormat(page, 'Grimoire backup').check()
    await backupMode(page, 'Replace').check()
    await previewBackup(page, file)
    const preview = backupPreview(page)
    await expect(preview.locator('.backup-note')).toHaveCount(0)
    await expect(preview.locator('.backup-totals li')).toHaveText(['1 copy in the backup', '1 unchanged', '1 to delete'])
    await expectPageAccessible(page)

    const save = preview.getByRole('button', { name: 'Replace Collection' })
    const title = 'Replace your collection?'
    await checkDialog(page, save, title, "This deletes 1 copy that is not in the backup. It can't be undone.")

    await page.keyboard.press('Enter')
    const dialog = page.getByRole('dialog', { name: title })
    await dialog.getByRole('button', { name: 'Cancel' }).focus()
    await page.keyboard.press('Enter')
    await expect(dialog).toBeHidden()
    await expectVisibleFocus(save)
    await expectCollectionElsewhere(context, ['Replace Drop', 'Replace Keep'])

    await page.keyboard.press('Enter')
    await dialog.getByRole('button', { name: 'Delete 1 Copy And Replace' }).click()
    await expect(page).toHaveURL(freshAt('/cards'))
    await expect(noticeStack(page)).toContainText('Collection replaced: 0 added, 0 updated, 1 deleted.')
    await expectCollection(page, ['Replace Keep'])
  })

  test('a stale backup apply after an edit in a second page asks for the file again', async ({ page, context }) => {
    await signIn(page, server('accounts'), { email: uniqueEmail('backup-stale') })
    await page.goto(freshAt('/cards/import-export'))
    await previewBackup(page, contractBackup('valid/minimal.grimoirebackup'))
    await expect(backupPreview(page).locator('.backup-totals li')).toHaveText(['1 copy in the backup', '1 to add'])

    const other = await context.newPage()
    await createManualCard(other, server('accounts'), 'Stale Edit')
    await other.close()

    await backupPreview(page).getByRole('button', { name: 'Merge Into Collection' }).click()
    const notice = page.getByTestId('backup-notice')
    await expect(notice).toHaveText(staleBackupMessage)
    await expect(notice).toBeFocused()
    await expect(backupPreview(page)).toHaveCount(0)
    await expect(backupFileInput(page)).toHaveValue('')
    await expect(backupDialog(page)).toBeHidden()
    await expectPageAccessible(page)
    await expectCollectionElsewhere(context, ['Stale Edit'])
  })
})
