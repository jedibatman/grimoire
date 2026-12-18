import { readFileSync } from 'node:fs'
import { join } from 'node:path'

import type { Download, Locator, Page } from '@playwright/test'

import { expect, expectAxeClean, expectNoHorizontalOverflow } from './fixtures'
import { repositoryRoot } from './stack'

// Import And Export page helpers. Backup files come from the shared contract fixtures in
// src/contracts/collection-backup/v1/, which the backend and iPhone reader tests also read.

const contractRoot = join(repositoryRoot, 'src', 'contracts', 'collection-backup', 'v1')

interface ContractCases {
  accountMarkers: { owner: string; otherOwner: string }
}

/** The contract's account markers. No stack user's marker equals `otherOwner`. */
export const accountMarkers = (JSON.parse(readFileSync(join(contractRoot, 'cases.json'), 'utf8')) as ContractCases)
  .accountMarkers

/** A file payload for `setInputFiles`. */
export interface FilePayload {
  name: string
  mimeType: string
  buffer: Buffer
}

/** A contract fixture backup, by its path under the contract folder (for example `valid/minimal.grimoirebackup`). */
export function contractBackup(path: string): FilePayload {
  return {
    name: path.split('/').at(-1) ?? path,
    mimeType: 'application/vnd.grimoire.collection-backup+json',
    buffer: readFileSync(join(contractRoot, path)),
  }
}

/** A backup file holding `document`, written as one JSON text. */
export function backupFile(name: string, document: BackupDocument): FilePayload {
  return { name, mimeType: 'application/vnd.grimoire.collection-backup+json', buffer: Buffer.from(JSON.stringify(document)) }
}

export interface BackupCopy {
  id: string
  game: string
  name: string
  set_code: string | null
  collector_number: string | null
  catalog_print_id: string | null
  finish: string
  condition: string
  notes: string | null
  inserted_at: string
  updated_at: string
}

export interface BackupDocument {
  format: string
  version: number
  exported_at: string
  source: string
  account?: string | null
  copies: BackupCopy[]
}

/** A lowercase hyphenated version 5 UUID, as the web writer's account marker is. */
export const accountMarkerPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-5[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/u

/** The ManaBox CSV export header (design, ManaBox CSV Export). */
export const manaBoxExportHeader = [
  'Name',
  'Set code',
  'Set name',
  'Collector number',
  'Foil',
  'Rarity',
  'Quantity',
  'ManaBox ID',
  'Scryfall ID',
  'Purchase price',
  'Misprint',
  'Altered',
  'Signed',
  'Condition',
  'Language',
  'Proxy',
  'Purchase price currency',
  'Added',
] as const

/** The text of a finished download. */
export async function downloadText(download: Download): Promise<string> {
  return readFileSync(await download.path(), 'utf8')
}

/** Clicks `link` and returns the download it starts. */
export async function downloadFrom(page: Page, link: Locator): Promise<Download> {
  const started = page.waitForEvent('download')
  await link.click()
  return started
}

/**
 * Parses CSV text into records: fields split on commas, a quoted field with its inner quotes
 * doubled, each line ending with a line feed. Returns the rows, header first.
 */
export function parseCsv(text: string): string[][] {
  const records: string[][] = []
  let record: string[] = []
  let field = ''
  let quoted = false
  for (let index = 0; index < text.length; index += 1) {
    const character = text[index]
    if (quoted) {
      if (character === '"' && text[index + 1] === '"') {
        field += '"'
        index += 1
      } else if (character === '"') {
        quoted = false
      } else {
        field += character
      }
    } else if (character === '"') {
      quoted = true
    } else if (character === ',') {
      record.push(field)
      field = ''
    } else if (character === '\n') {
      record.push(field)
      records.push(record)
      record = []
      field = ''
    } else {
      field += character
    }
  }
  if (field !== '' || record.length > 0) {
    record.push(field)
    records.push(record)
  }
  return records
}

/** CSV records as objects keyed by the header. */
export function csvObjects(records: readonly string[][]): Record<string, string>[] {
  const [header = [], ...rows] = records
  return rows.map((row) => Object.fromEntries(header.map((name, index) => [name, row[index] ?? ''])))
}

/** The import section's file type radio. */
export function importFormat(page: Page, label: 'ManaBox CSV' | 'Grimoire backup'): Locator {
  return page.getByRole('group', { name: 'Import from' }).getByRole('radio', { name: label, exact: true })
}

/** The export section's file type radio. */
export function exportFormat(page: Page, label: 'ManaBox CSV' | 'Grimoire backup'): Locator {
  return page.getByRole('group', { name: 'Export as' }).getByRole('radio', { name: label, exact: true })
}

/** The backup mode radio. */
export function backupMode(page: Page, label: 'Merge' | 'Replace'): Locator {
  return page.getByRole('group', { name: 'How to restore' }).getByRole('radio', { name: label, exact: true })
}

/** The No-Account choice, shown for a backup that names no account. */
export function noAccountGroup(page: Page): Locator {
  return page.getByRole('group', { name: "This backup doesn't name a Grimoire account" })
}

export function backupFileInput(page: Page): Locator {
  return page.getByLabel('Grimoire backup file')
}

export function backupPreview(page: Page): Locator {
  return page.getByTestId('backup-preview')
}

export function backupDialog(page: Page): Locator {
  return page.locator('dialog.backup-dialog')
}

/** The export section's copy count and left-out line. */
export function exportSummary(page: Page): Locator {
  return page.locator('.export-summary')
}

/** Chooses Grimoire backup, then `file`, and waits for the preview or the refusal. */
export async function previewBackup(page: Page, file: FilePayload): Promise<void> {
  await importFormat(page, 'Grimoire backup').check()
  await backupFileInput(page).setInputFiles(file)
  await expect(page.getByTestId('backup-preview').or(page.getByTestId('backup-refused'))).toBeVisible()
}

/** Axe and sideways scrolling, on the Import And Export page. */
export async function expectPageAccessible(page: Page): Promise<void> {
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Import And Export')
  await expectAxeClean(page)
  await expectNoHorizontalOverflow(page)
}

/** True while focus is inside an open dialog. */
export function focusInDialog(page: Page): Promise<boolean> {
  return page.evaluate(() => document.activeElement?.closest('dialog[open]') !== null)
}
