import type {
  CollectionBackupChange,
  CollectionBackupIssue,
  CollectionBackupTotals,
  CollectionExportSummary,
  CollectionGrimoireBackupApplied,
  CollectionGrimoireBackupPreview,
  CollectionManaBoxCsvApplied,
  CollectionNoAccountIds,
} from '@/api'
import { formatCount } from '@/shared/numbers'

import { copyCount, entryCount, importConditionLabel, importFinishLabel, rows } from './presentation'

/** The two Grimoire backup import modes. */
export type BackupMode = 'merge' | 'replace'

/** The import page's file types, in the order the page offers them; the first is the default. */
export const importFormats = [
  {
    value: 'manabox-csv',
    label: 'ManaBox CSV',
    hint: 'A collection, binder, or list export from ManaBox. Adds Magic copies and never changes the ones you have.',
  },
  {
    value: 'grimoire-backup',
    label: 'Grimoire backup',
    hint: 'A backup from Grimoire on the web or the iPhone app. Merges into your collection or replaces it.',
  },
] as const

/** The export section's file types, in the order the page offers them; the first is the default. */
export const exportFormats = [
  {
    value: 'grimoire-backup',
    label: 'Grimoire backup',
    hint: 'Every copy in your collection, with notes and dates. Restore it here or in the Grimoire iPhone app.',
    download: 'Download Backup',
  },
  {
    value: 'manabox-csv',
    label: 'ManaBox CSV',
    hint: 'Magic copies with a catalog print, counted by print, finish, and condition. Notes are not included.',
    download: 'Download ManaBox CSV',
  },
] as const

// ManaBox CSV import ------------------------------------------------------------------------

/** Import preview rows shown per page. */
export const importPageSize = 100

/** "Imported 5 copies into 2 entries and skipped 1 row." */
export function importedMessage(result: CollectionManaBoxCsvApplied): string {
  const skipped = result.rowsSkipped > 0 ? ` and skipped ${rows(result.rowsSkipped)}` : ''
  return `Imported ${copyCount(result.copiesAdded)} into ${entryCount(result.groupsTouched)}${skipped}.`
}

/** "Showing rows 101 to 200 of 250." */
export function importPageText(page: number, total: number): string {
  const first = page * importPageSize + 1
  const last = Math.min(total, (page + 1) * importPageSize)
  return `Showing rows ${formatCount(first)} to ${formatCount(last)} of ${formatCount(total)}.`
}

export const staleImportMessage =
  'The catalog changed since this preview, so nothing was saved. Choose the file again to preview it with the current catalog.'

// Grimoire backup import --------------------------------------------------------------------

/** The largest backup file, in bytes; a larger one is refused before it is sent. */
export const backupFileLimitBytes = 67_108_864

export const backupTooLargeMessage = 'The file is larger than 64 MiB.'

/** The mode choice, Merge first (the default). */
export const backupModes: readonly { value: BackupMode; label: string; hint: string }[] = [
  {
    value: 'merge',
    label: 'Merge',
    hint: 'add new copies and update changed ones. Nothing is removed, so copies you deleted since the backup come back.',
  },
  {
    value: 'replace',
    label: 'Replace',
    hint: 'make your collection match the backup exactly. Copies not in the backup are deleted.',
  },
]

/** The choice for a backup that names no account, Match copies by ID first (the default). */
export const noAccountChoice: {
  legend: string
  options: readonly { value: CollectionNoAccountIds; label: string; hint: string }[]
} = {
  legend: "This backup doesn't name a Grimoire account",
  options: [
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
  ],
}

/**
 * The file-level codes that stop a backup before any row is evaluated (orders 1 to 10): a preview
 * holding one is the refused state.
 */
const refusingCodes: ReadonlySet<string> = new Set([
  'file_too_large',
  'invalid_encoding',
  'malformed_json',
  'unsupported_format',
  'newer_version',
  'unsupported_version',
  'invalid_document',
  'too_many_copies',
  'duplicate_copy_id',
  'catalog_not_synced',
])

/** The file-level issue that refused the backup, or null when a row was evaluated. */
export function refusingIssue<Issue extends Pick<CollectionBackupIssue, 'index' | 'code'>>(preview: {
  readonly issues: readonly Issue[]
}): Issue | null {
  return preview.issues.find((issue) => issue.index === null && refusingCodes.has(issue.code)) ?? null
}

/** A backup envelope's mode: the server answers `merge` or `replace`. */
export function backupModeOf(mode: string): BackupMode {
  return mode === 'replace' ? 'replace' : 'merge'
}

/** The totals, hiding zero counts except the copies read. */
export function backupTotalsText(totals: CollectionBackupTotals): string[] {
  const parts: [number, string][] = [
    [totals.copiesToCreate, 'to add'],
    [totals.copiesToUpdate, 'to update'],
    [totals.copiesUnchanged, 'unchanged'],
    [totals.copiesKeptNewer, 'newer here, kept'],
    [totals.copiesSkipped, 'skipped'],
    [totals.copiesToDelete, 'to delete'],
  ]
  return [
    `${copyCount(totals.copiesRead)} in the backup`,
    ...parts.filter(([count]) => count > 0).map(([count, label]) => `${formatCount(count)} ${label}`),
  ]
}

const actionLabels: Readonly<Record<CollectionBackupChange['action'], string>> = {
  create: 'Add',
  update: 'Update',
  delete: 'Delete',
}

/** A change group's cells: Action, Card, Set, Number, Finish, Condition, Copies. */
export function changeGroupCells(change: CollectionBackupChange): string[] {
  return [
    actionLabels[change.action],
    change.name,
    change.setCode ?? '',
    change.collectorNumber ?? '',
    importFinishLabel(change.finish),
    importConditionLabel(change.condition),
    formatCount(change.copies),
  ]
}

/** Change groups shown per page. */
export const changesPageSize = 100

/** "Showing changes 101 to 200 of 250." */
export function changesPageText(page: number, total: number): string {
  const first = page * changesPageSize + 1
  const last = Math.min(total, (page + 1) * changesPageSize)
  return `Showing changes ${formatCount(first)} to ${formatCount(last)} of ${formatCount(total)}.`
}

function severityLabel(severity: CollectionBackupIssue['severity']): string {
  return severity === 'error' ? 'Error' : 'Warning'
}

/** "Error: copy 3: {message}"; a file-level issue has no copy. The page shows the code after it. */
export function backupIssueLine(issue: Pick<CollectionBackupIssue, 'severity' | 'index' | 'message'>): string {
  const copy = issue.index === null ? '' : `copy ${String(issue.index + 1)}: `
  return `${severityLabel(issue.severity)}: ${copy}${issue.message}`
}

/** "Error: invalid_name, 2 copies". */
export function backupIssueCountLine(count: CollectionGrimoireBackupPreview['issueCounts'][number]): string {
  return `${severityLabel(count.severity)}: ${count.code}, ${copyCount(count.count)}`
}

/** "Showing the first 1,000 of 1,234 issues." */
export function issuesTruncatedNote(total: number): string {
  return `Showing the first 1,000 of ${formatCount(total)} issues.`
}

export const changesTruncatedNote = 'Showing the first 2,000 changes.'

const deletionClause = ', and every copy now in your collection will be deleted'

/** The note above the totals of a complete preview of another account's backup. */
export function anotherAccountNote(mode: BackupMode, copiesToDelete: number): string {
  if (mode === 'merge') {
    return 'This backup came from another Grimoire account, so its copies will be added as new copies. Merging it again will add them again. If it is your own backup from an older account, Replace makes your collection match it instead.'
  }
  return `This backup came from another Grimoire account, so its copies will be added as new copies${copiesToDelete > 0 ? deletionClause : ''}.`
}

/** The note above the totals of a complete preview of a backup naming no account, added as new. */
export function addedAsNewNote(mode: BackupMode, copiesToDelete: number): string {
  if (mode === 'merge') {
    return 'Every copy in this backup will be added as a new copy. Merging it again will add them again.'
  }
  return `Every copy in this backup will be added as a new copy${copiesToDelete > 0 ? deletionClause : ''}.`
}

/** Follows the another-account note when the backup came from an iPhone. */
export const iphoneSentence =
  "To keep the iPhone in step with this account, replace the iPhone's collection with a backup exported here."

/** What the live region says when a backup preview opens. */
export function backupPreviewSpoken(state: 'ready' | 'incomplete' | 'refused', totals: CollectionBackupTotals): string {
  if (state === 'refused') {
    return 'The file was not restored. Nothing has been saved.'
  }
  if (state === 'incomplete') {
    return 'The backup needs attention. Nothing has been saved.'
  }
  const parts = [
    `${formatCount(totals.copiesToCreate)} to add`,
    ...(totals.copiesToUpdate > 0 ? [`${formatCount(totals.copiesToUpdate)} to update`] : []),
    ...(totals.copiesToDelete > 0 ? [`${formatCount(totals.copiesToDelete)} to delete`] : []),
  ]
  return `Preview ready: ${parts.join(', ')}. Nothing has been saved.`
}

/** The saved message, by mode. */
export function backupAppliedMessage(mode: BackupMode, applied: CollectionGrimoireBackupApplied): string {
  const added = `${formatCount(applied.copiesCreated)} added, ${formatCount(applied.copiesUpdated)} updated`
  return mode === 'merge'
    ? `Backup merged: ${added}.`
    : `Collection replaced: ${added}, ${formatCount(applied.copiesDeleted)} deleted.`
}

export const staleBackupMessage =
  'Your collection or the catalog changed since the preview. Choose the file again to see a fresh preview.'

// The two confirmation dialogs ---------------------------------------------------------------

export const replaceDialogTitle = 'Replace your collection?'

/** "This deletes 12 copies that are not in the backup. It can't be undone." */
export function replaceDialogText(copiesToDelete: number): string {
  const deleted = copiesToDelete === 1 ? '1 copy that is' : `${formatCount(copiesToDelete)} copies that are`
  return `This deletes ${deleted} not in the backup. It can't be undone.`
}

/** The replace dialog's text when the backup's copies are added as new: every copy now held goes. */
export function anotherAccountReplaceDialogText(copiesToDelete: number): string {
  const held = copiesToDelete === 1 ? 'the 1 copy' : `all ${formatCount(copiesToDelete)} copies`
  return `This deletes ${held} in your collection and adds the backup's copies as new copies. It can't be undone.`
}

/** "Delete 12 Copies And Replace". */
export function replaceDialogConfirm(copiesToDelete: number): string {
  return `Delete ${formatCount(copiesToDelete)} ${copiesToDelete === 1 ? 'Copy' : 'Copies'} And Replace`
}

export const anotherAccountDialogTitle = 'Add copies from another account?'

/** The another-account dialog's text, by mode; `copiesToCreate` is the preview's "to add" total. */
export function anotherAccountDialogText(mode: BackupMode, copiesToCreate: number): string {
  const one = copiesToCreate === 1
  const added = one
    ? '1 of its copies will be added as a new copy'
    : `${formatCount(copiesToCreate)} of its copies will be added as new copies`
  const again = mode === 'merge' ? `, and merging this backup again will add ${one ? 'it' : 'them'} again` : ''
  return `This backup came from another Grimoire account. ${added}${again}.`
}

/** "Add 3 Copies", "Add 1 Copy". */
export function anotherAccountDialogConfirm(copiesToCreate: number): string {
  return `Add ${formatCount(copiesToCreate)} ${copiesToCreate === 1 ? 'Copy' : 'Copies'}`
}

// Export ------------------------------------------------------------------------------------

/** "100 copies go into this file." */
export function exportSummaryText(summary: Pick<CollectionExportSummary, 'copiesIncluded'>): string {
  return summary.copiesIncluded === 1
    ? '1 copy goes into this file.'
    : `${formatCount(summary.copiesIncluded)} copies go into this file.`
}

const leftOutParts: readonly { reason: string; part: (count: number) => string }[] = [
  { reason: 'not_magic', part: (count) => `${formatCount(count)} not Magic ${count === 1 ? 'card' : 'cards'}` },
  { reason: 'no_print', part: (count) => `${formatCount(count)} without a catalog print` },
  { reason: 'unknown_finish', part: (count) => `${formatCount(count)} with an unknown finish` },
  { reason: 'unsupported_value', part: (count) => `${formatCount(count)} with a value ManaBox CSV can't hold` },
]

/** What the file leaves out and why, or null when it leaves nothing out. */
export function exportLeftOutText(summary: Pick<CollectionExportSummary, 'leftOut'>): string | null {
  const counts = new Map(summary.leftOut.map((entry) => [entry.reason, entry.copies]))
  const parts = leftOutParts
    .map(({ reason, part }) => ({ count: counts.get(reason) ?? 0, part }))
    .filter(({ count }) => count > 0)
  const total = parts.reduce((sum, { count }) => sum + count, 0)
  if (total === 0) {
    return null
  }
  const lead = total === 1 ? '1 copy is left out' : `${formatCount(total)} copies are left out`
  return `${lead}: ${parts.map(({ count, part }) => part(count)).join(', ')}.`
}

export const exportSummaryLoading = 'Counting your copies…'
export const exportSummaryFailed = 'The copy count could not be read just now.'
