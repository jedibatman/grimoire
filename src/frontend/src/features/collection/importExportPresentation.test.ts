import { describe, expect, it } from 'vitest'

import type { CollectionBackupChange, CollectionBackupIssue, CollectionBackupTotals, CollectionExportSummary } from '@/api'

import {
  addedAsNewNote,
  anotherAccountDialogConfirm,
  anotherAccountDialogText,
  anotherAccountDialogTitle,
  anotherAccountNote,
  anotherAccountReplaceDialogText,
  backupAppliedMessage,
  backupIssueCountLine,
  backupIssueLine,
  backupPreviewSpoken,
  backupTotalsText,
  changeGroupCells,
  changesPageSize,
  changesPageText,
  changesTruncatedNote,
  exportLeftOutText,
  exportSummaryText,
  importedMessage,
  importPageSize,
  importPageText,
  iphoneSentence,
  issuesTruncatedNote,
  noAccountChoice,
  replaceDialogConfirm,
  replaceDialogText,
  replaceDialogTitle,
  staleBackupMessage,
  staleImportMessage,
} from './importExportPresentation'

const totals = (overrides: Partial<CollectionBackupTotals> = {}): CollectionBackupTotals => ({
  copiesRead: 0,
  copiesToCreate: 0,
  copiesToUpdate: 0,
  copiesUnchanged: 0,
  copiesKeptNewer: 0,
  copiesSkipped: 0,
  copiesToDelete: 0,
  ...overrides,
})

const change = (overrides: Partial<CollectionBackupChange> = {}): CollectionBackupChange => ({
  action: 'create',
  game: 'mtg',
  name: 'Lightning Bolt',
  setCode: 'STA',
  collectorNumber: '105',
  catalogPrintId: 'b14fae63-2e82-49c1-8e62-d84a65f27479',
  finish: 'foil',
  condition: 'near_mint',
  notes: null,
  copies: 2,
  ...overrides,
})

const issue = (overrides: Partial<CollectionBackupIssue> = {}): CollectionBackupIssue => ({
  severity: 'error',
  code: 'invalid_name',
  index: 2,
  copyId: null,
  message: "This copy's name is missing, longer than 255 characters, or holds a character that isn't allowed.",
  details: {},
  ...overrides,
})

const summary = (overrides: Partial<CollectionExportSummary> = {}): CollectionExportSummary => ({
  format: 'manabox-csv',
  copies: 120,
  copiesIncluded: 100,
  leftOut: [],
  ...overrides,
})

describe('the ManaBox CSV import text', () => {
  it('pages rows by 100 and names the range', () => {
    expect(importPageSize).toBe(100)
    expect(importPageText(1, 250)).toBe('Showing rows 101 to 200 of 250.')
    expect(importPageText(2, 250)).toBe('Showing rows 201 to 250 of 250.')
  })

  it('names what a save imported, and the stale message', () => {
    expect(importedMessage({ copiesAdded: 5, groupsTouched: 2, rowsSkipped: 1 })).toBe(
      'Imported 5 copies into 2 entries and skipped 1 row.',
    )
    expect(importedMessage({ copiesAdded: 1, groupsTouched: 1, rowsSkipped: 0 })).toBe('Imported 1 copy into 1 entry.')
    expect(staleImportMessage).toBe(
      'The catalog changed since this preview, so nothing was saved. Choose the file again to preview it with the current catalog.',
    )
  })
})

describe('counts above 999', () => {
  it('separates thousands in the ManaBox CSV import text', () => {
    expect(importPageText(10, 2_500)).toBe('Showing rows 1,001 to 1,100 of 2,500.')
    expect(importedMessage({ copiesAdded: 11_718, groupsTouched: 5_552, rowsSkipped: 1_000 })).toBe(
      'Imported 11,718 copies into 5,552 entries and skipped 1,000 rows.',
    )
  })

  it('separates thousands in the backup preview, spoken and saved text, but not in a position in the file', () => {
    expect(
      backupTotalsText(
        totals({
          copiesRead: 9_000,
          copiesToCreate: 1_001,
          copiesToUpdate: 1_002,
          copiesUnchanged: 1_003,
          copiesKeptNewer: 1_004,
          copiesSkipped: 1_005,
          copiesToDelete: 1_006,
        }),
      ),
    ).toEqual([
      '9,000 copies in the backup',
      '1,001 to add',
      '1,002 to update',
      '1,003 unchanged',
      '1,004 newer here, kept',
      '1,005 skipped',
      '1,006 to delete',
    ])
    expect(changeGroupCells(change({ copies: 1_000 })).at(-1)).toBe('1,000')
    expect(changesPageText(10, 2_000)).toBe('Showing changes 1,001 to 1,100 of 2,000.')
    expect(backupIssueCountLine({ severity: 'error', code: 'invalid_name', count: 1_000 })).toBe(
      'Error: invalid_name, 1,000 copies',
    )
    expect(backupIssueLine(issue({ index: 1_233, message: 'The name is missing.' }))).toBe(
      'Error: copy 1234: The name is missing.',
    )
    expect(
      backupPreviewSpoken('ready', totals({ copiesToCreate: 1_001, copiesToUpdate: 1_002, copiesToDelete: 1_003 })),
    ).toBe('Preview ready: 1,001 to add, 1,002 to update, 1,003 to delete. Nothing has been saved.')
    const applied = { copiesCreated: 1_001, copiesUpdated: 1_002, copiesDeleted: 1_003, copiesUnchanged: 0, copiesKeptNewer: 0, copiesSkipped: 0 }
    expect(backupAppliedMessage('merge', applied)).toBe('Backup merged: 1,001 added, 1,002 updated.')
    expect(backupAppliedMessage('replace', applied)).toBe('Collection replaced: 1,001 added, 1,002 updated, 1,003 deleted.')
  })

  it('separates thousands in the replace and another-account dialogs', () => {
    expect(replaceDialogText(1_200)).toBe("This deletes 1,200 copies that are not in the backup. It can't be undone.")
    expect(replaceDialogConfirm(1_200)).toBe('Delete 1,200 Copies And Replace')
    expect(anotherAccountReplaceDialogText(11_718)).toBe(
      "This deletes all 11,718 copies in your collection and adds the backup's copies as new copies. It can't be undone.",
    )
    expect(anotherAccountDialogText('replace', 11_718)).toBe(
      'This backup came from another Grimoire account. 11,718 of its copies will be added as new copies.',
    )
    expect(anotherAccountDialogConfirm(11_718)).toBe('Add 11,718 Copies')
  })

  it('separates thousands in the export summary', () => {
    expect(exportSummaryText(summary({ copiesIncluded: 11_718 }))).toBe('11,718 copies go into this file.')
    expect(
      exportLeftOutText(
        summary({
          leftOut: [
            { reason: 'not_magic', copies: 1_001 },
            { reason: 'no_print', copies: 1_002 },
            { reason: 'unknown_finish', copies: 1_003 },
            { reason: 'unsupported_value', copies: 1_004 },
          ],
        }),
      ),
    ).toBe(
      "4,010 copies are left out: 1,001 not Magic cards, 1,002 without a catalog print, 1,003 with an unknown finish, 1,004 with a value ManaBox CSV can't hold.",
    )
  })
})

describe('the backup preview text', () => {
  it('lists the totals, hiding zero counts except the copies read', () => {
    expect(backupTotalsText(totals())).toEqual(['0 copies in the backup'])
    expect(backupTotalsText(totals({ copiesRead: 1, copiesToCreate: 1 }))).toEqual(['1 copy in the backup', '1 to add'])
    expect(
      backupTotalsText(
        totals({
          copiesRead: 9,
          copiesToCreate: 1,
          copiesToUpdate: 2,
          copiesUnchanged: 3,
          copiesKeptNewer: 1,
          copiesSkipped: 2,
          copiesToDelete: 4,
        }),
      ),
    ).toEqual([
      '9 copies in the backup',
      '1 to add',
      '2 to update',
      '3 unchanged',
      '1 newer here, kept',
      '2 skipped',
      '4 to delete',
    ])
  })

  it('writes each change group as its table cells', () => {
    expect(changeGroupCells(change())).toEqual(['Add', 'Lightning Bolt', 'STA', '105', 'Foil', 'Near Mint', '2'])
    expect(
      changeGroupCells(
        change({ action: 'update', setCode: null, collectorNumber: null, finish: 'unknown', condition: 'damaged', copies: 1 }),
      ),
    ).toEqual(['Update', 'Lightning Bolt', '', '', 'Unknown', 'Damaged', '1'])
    expect(changeGroupCells(change({ action: 'delete', finish: 'nonfoil', condition: 'light_played' }))).toEqual([
      'Delete',
      'Lightning Bolt',
      'STA',
      '105',
      'Nonfoil',
      'Light Played',
      '2',
    ])
  })

  it('pages change groups by 100 and names the range', () => {
    expect(changesPageSize).toBe(100)
    expect(changesPageText(1, 250)).toBe('Showing changes 101 to 200 of 250.')
    expect(changesPageText(0, 40)).toBe('Showing changes 1 to 40 of 40.')
  })

  it('writes an issue line from one, and a file-level issue without a copy', () => {
    expect(backupIssueLine(issue())).toBe(
      "Error: copy 3: This copy's name is missing, longer than 255 characters, or holds a character that isn't allowed.",
    )
    expect(backupIssueLine(issue({ severity: 'warning', index: 0, message: 'The catalog details differ.' }))).toBe(
      'Warning: copy 1: The catalog details differ.',
    )
    expect(backupIssueLine(issue({ index: null, message: 'The file is not valid JSON.' }))).toBe('Error: The file is not valid JSON.')
  })

  it('writes an issue count line with its singular form', () => {
    expect(backupIssueCountLine({ severity: 'error', code: 'invalid_name', count: 2 })).toBe('Error: invalid_name, 2 copies')
    expect(backupIssueCountLine({ severity: 'warning', code: 'print_not_in_catalog', count: 1 })).toBe(
      'Warning: print_not_in_catalog, 1 copy',
    )
  })

  it('notes when either list was cut short', () => {
    expect(issuesTruncatedNote(1234)).toBe('Showing the first 1,000 of 1,234 issues.')
    expect(changesTruncatedNote).toBe('Showing the first 2,000 changes.')
  })

  it("writes the another-account notes, Replace's deletion clause only when copies are deleted", () => {
    expect(anotherAccountNote('merge', 0)).toBe(
      'This backup came from another Grimoire account, so its copies will be added as new copies. Merging it again will add them again. If it is your own backup from an older account, Replace makes your collection match it instead.',
    )
    expect(anotherAccountNote('merge', 3)).toBe(anotherAccountNote('merge', 0))
    expect(anotherAccountNote('replace', 0)).toBe(
      'This backup came from another Grimoire account, so its copies will be added as new copies.',
    )
    expect(anotherAccountNote('replace', 1)).toBe(
      'This backup came from another Grimoire account, so its copies will be added as new copies, and every copy now in your collection will be deleted.',
    )
    expect(iphoneSentence).toBe(
      "To keep the iPhone in step with this account, replace the iPhone's collection with a backup exported here.",
    )
  })

  it("writes the added-as-new notes, Replace's deletion clause only when copies are deleted", () => {
    expect(addedAsNewNote('merge', 2)).toBe(
      'Every copy in this backup will be added as a new copy. Merging it again will add them again.',
    )
    expect(addedAsNewNote('replace', 0)).toBe('Every copy in this backup will be added as a new copy.')
    expect(addedAsNewNote('replace', 2)).toBe(
      'Every copy in this backup will be added as a new copy, and every copy now in your collection will be deleted.',
    )
  })

  it('names the No-Account choice, its legend and two options', () => {
    expect(noAccountChoice.legend).toBe("This backup doesn't name a Grimoire account")
    expect(noAccountChoice.options).toEqual([
      {
        value: 'use',
        label: 'Match copies by ID',
        hint: "copies you already have are matched, so importing it again doesn't duplicate them. Choose this for a backup from your own iPhone.",
      },
      {
        value: 'new',
        label: 'Add every copy as new',
        hint: 'every copy in the backup is added as a new copy, even ones you already have.',
      },
    ])
  })

  it('says what is spoken when a preview opens', () => {
    expect(backupPreviewSpoken('ready', totals({ copiesToCreate: 0 }))).toBe('Preview ready: 0 to add. Nothing has been saved.')
    expect(backupPreviewSpoken('ready', totals({ copiesToCreate: 1, copiesToUpdate: 2, copiesToDelete: 3 }))).toBe(
      'Preview ready: 1 to add, 2 to update, 3 to delete. Nothing has been saved.',
    )
    expect(backupPreviewSpoken('ready', totals({ copiesToCreate: 4, copiesToDelete: 1 }))).toBe(
      'Preview ready: 4 to add, 1 to delete. Nothing has been saved.',
    )
    expect(backupPreviewSpoken('incomplete', totals())).toBe('The backup needs attention. Nothing has been saved.')
    expect(backupPreviewSpoken('refused', totals())).toBe('The file was not restored. Nothing has been saved.')
  })

  it('names the saved and stale messages', () => {
    const applied = { copiesCreated: 1, copiesUpdated: 2, copiesDeleted: 3, copiesUnchanged: 0, copiesKeptNewer: 0, copiesSkipped: 0 }
    expect(backupAppliedMessage('merge', applied)).toBe('Backup merged: 1 added, 2 updated.')
    expect(backupAppliedMessage('replace', applied)).toBe('Collection replaced: 1 added, 2 updated, 3 deleted.')
    expect(staleBackupMessage).toBe(
      'Your collection or the catalog changed since the preview. Choose the file again to see a fresh preview.',
    )
  })
})

describe('the backup dialogs', () => {
  it('asks before a replace that deletes copies', () => {
    expect(replaceDialogTitle).toBe('Replace your collection?')
    expect(replaceDialogText(12)).toBe('This deletes 12 copies that are not in the backup. It can\'t be undone.')
    expect(replaceDialogText(1)).toBe('This deletes 1 copy that is not in the backup. It can\'t be undone.')
    expect(replaceDialogConfirm(12)).toBe('Delete 12 Copies And Replace')
    expect(replaceDialogConfirm(1)).toBe('Delete 1 Copy And Replace')
  })

  it("names every copy a replace deletes when the backup's copies come in as new, with the singular", () => {
    expect(anotherAccountReplaceDialogText(4)).toBe(
      "This deletes all 4 copies in your collection and adds the backup's copies as new copies. It can't be undone.",
    )
    expect(anotherAccountReplaceDialogText(1)).toBe(
      "This deletes the 1 copy in your collection and adds the backup's copies as new copies. It can't be undone.",
    )
  })

  it("asks before adding another account's copies, by mode, with the singular", () => {
    expect(anotherAccountDialogTitle).toBe('Add copies from another account?')
    expect(anotherAccountDialogText('merge', 3)).toBe(
      'This backup came from another Grimoire account. 3 of its copies will be added as new copies, and merging this backup again will add them again.',
    )
    expect(anotherAccountDialogText('merge', 1)).toBe(
      'This backup came from another Grimoire account. 1 of its copies will be added as a new copy, and merging this backup again will add it again.',
    )
    expect(anotherAccountDialogText('replace', 3)).toBe(
      'This backup came from another Grimoire account. 3 of its copies will be added as new copies.',
    )
    expect(anotherAccountDialogText('replace', 1)).toBe(
      'This backup came from another Grimoire account. 1 of its copies will be added as a new copy.',
    )
    expect(anotherAccountDialogConfirm(3)).toBe('Add 3 Copies')
    expect(anotherAccountDialogConfirm(1)).toBe('Add 1 Copy')
  })
})

describe('the export summary text', () => {
  it('says how many copies go into the file, with the singular', () => {
    expect(exportSummaryText(summary())).toBe('100 copies go into this file.')
    expect(exportSummaryText(summary({ copiesIncluded: 1 }))).toBe('1 copy goes into this file.')
  })

  it('says what is left out and why, omitting zero parts, with the singulars', () => {
    expect(exportLeftOutText(summary())).toBeNull()
    expect(
      exportLeftOutText(
        summary({
          leftOut: [
            { reason: 'not_magic', copies: 12 },
            { reason: 'no_print', copies: 8 },
          ],
        }),
      ),
    ).toBe('20 copies are left out: 12 not Magic cards, 8 without a catalog print.')
    expect(
      exportLeftOutText(
        summary({
          leftOut: [
            { reason: 'not_magic', copies: 1 },
            { reason: 'unknown_finish', copies: 2 },
            { reason: 'unsupported_value', copies: 3 },
          ],
        }),
      ),
    ).toBe("6 copies are left out: 1 not Magic card, 2 with an unknown finish, 3 with a value ManaBox CSV can't hold.")
    expect(exportLeftOutText(summary({ leftOut: [{ reason: 'no_print', copies: 1 }] }))).toBe(
      '1 copy is left out: 1 without a catalog print.',
    )
  })
})
