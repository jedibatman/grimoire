import { HttpResponse } from 'msw'

import type {
  CollectionBackupChange,
  CollectionBackupIssue,
  CollectionGrimoireBackupPreview,
  CollectionImportPreview,
  CollectionImportRow,
  CollectionManaBoxCsvPreview,
} from '@/api'

/** Test data for the Import And Export page's suites. */

export const traceId = '00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01'
export const fingerprint = 'f'.repeat(64)
export const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'

export function problem(status: number, body: Record<string, unknown>, headers: Record<string, string> = {}) {
  return HttpResponse.json(
    { title: 'Problem', status, traceId, ...body },
    { status, headers: { 'Content-Type': 'application/problem+json', ...headers } },
  )
}

export function sessionAnswer() {
  return HttpResponse.json({
    authenticated: true,
    userId,
    email: 'collector@example.test',
    recentAuthenticationExpiresAt: null,
    providers: [],
  })
}

export function antiforgeryAnswer() {
  return HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' })
}

/**
 * The parts of a multipart body by name: a file part as its file name, any other as its value.
 * The test runtime's multipart encoder cannot read jsdom's File, so neither a file's bytes nor its
 * name are compared; a save test checks the File appended instead.
 */
export function multipartFields(body: string): Record<string, string> {
  const fields: Record<string, string> = {}
  for (const part of body.split(/--[-\w]+/u)) {
    const match = /name="([^"]+)"(?:; filename="([^"]*)")?\r\n(?:[^\r]+\r\n)*\r\n([\s\S]*)\r\n$/u.exec(part)
    if (match?.[1] !== undefined) {
      fields[match[1]] = match[2] ?? match[3] ?? ''
    }
  }
  return fields
}

// ManaBox CSV ---------------------------------------------------------------------------------

export const manaBoxSourceText = 'Name,Set code,Collector number,Foil,Quantity,Scryfall ID\nLightning Bolt,STA,105,foil,2,b14fae63\n'

export const csv = () => new File([manaBoxSourceText], 'export.csv', { type: 'text/csv' })

export function manaBoxRow(overrides: Partial<CollectionImportRow> = {}): CollectionImportRow {
  return {
    lineNumber: 2,
    status: 'importable',
    sourceName: 'Lightning Bolt',
    sourceSetCode: 'sta',
    sourceCollectorNumber: '105',
    print: { id: 'b14fae63-2e82-49c1-8e62-d84a65f27479', name: 'Lightning Bolt', setCode: 'sta', collectorNumber: '105' },
    finish: 'foil',
    condition: 'near_mint',
    copies: 2,
    ...overrides,
  }
}

/** The parts of a ManaBox preview a test changes: its completeness and its `manaBoxCsv` section. */
export type ManaBoxPreviewParts = Partial<Pick<CollectionImportPreview, 'complete'> & CollectionManaBoxCsvPreview>

/** A ManaBox CSV preview envelope, by default complete with one importable and one skipped row. */
export function manaBoxPreview({ complete = true, ...section }: ManaBoxPreviewParts = {}): CollectionImportPreview {
  return {
    format: 'manabox-csv',
    mode: 'add',
    complete,
    previewFingerprint: fingerprint,
    sourceHash: 'a'.repeat(64),
    manaBoxCsv: {
      totals: { rowsRead: 2, importableRows: 1, skippedRows: 1, copiesToAdd: 2, importGroups: 1 },
      rows: [
        manaBoxRow(),
        manaBoxRow({
          lineNumber: 3,
          status: 'skipped',
          sourceName: 'Nonexistent Card',
          sourceSetCode: 'zzz',
          sourceCollectorNumber: '9',
          print: null,
          copies: 1,
        }),
      ],
      issues: [
        { severity: 'error', code: 'print_not_found', message: 'No catalog printing matches this row.', lineNumber: 3, details: {} },
      ],
      ...section,
    },
    grimoireBackup: null,
  }
}

export const refusedManaBoxPreview = manaBoxPreview({
  complete: false,
  totals: { rowsRead: 0, importableRows: 0, skippedRows: 0, copiesToAdd: 0, importGroups: 0 },
  rows: [],
  issues: [
    {
      severity: 'error',
      code: 'unsupported_csv_header',
      message: 'The file is not a ManaBox export: its header is missing or repeats a required column.',
      lineNumber: null,
      details: { duplicated: '', missing: 'Collector number, Foil, Scryfall ID' },
    },
  ],
})

export const manaBoxApplied = {
  format: 'manabox-csv',
  manaBoxCsv: { copiesAdded: 2, groupsTouched: 1, rowsSkipped: 1 },
  grimoireBackup: null,
}

// Grimoire backup -----------------------------------------------------------------------------

export const backupFile = (name = 'grimoire-2026-12-08.grimoirebackup') =>
  new File(['{"format":"grimoire-collection-backup"}'], name, { type: 'application/vnd.grimoire.collection-backup+json' })

export function backupChange(overrides: Partial<CollectionBackupChange> = {}): CollectionBackupChange {
  return {
    action: 'create',
    game: 'mtg',
    name: 'Lightning Bolt',
    setCode: 'STA',
    collectorNumber: '105',
    catalogPrintId: 'b14fae63-2e82-49c1-8e62-d84a65f27479',
    finish: 'foil',
    condition: 'near_mint',
    notes: null,
    copies: 1,
    ...overrides,
  }
}

export function backupIssue(overrides: Partial<CollectionBackupIssue> = {}): CollectionBackupIssue {
  return {
    severity: 'warning',
    code: 'print_not_in_catalog',
    index: 1,
    copyId: '71000000-0000-4000-8000-000000000002',
    message: "This print isn't in the card catalog. The copy is restored without a print and has no price.",
    details: {},
    ...overrides,
  }
}

type BackupDocument = NonNullable<CollectionGrimoireBackupPreview['document']>

/** The parts of a backup preview a test changes. */
export interface BackupPreviewParts {
  mode?: 'merge' | 'replace'
  complete?: boolean
  account?: BackupDocument['account']
  source?: string
  document?: CollectionGrimoireBackupPreview['document']
  totals?: Partial<CollectionGrimoireBackupPreview['totals']>
  section?: Partial<Omit<CollectionGrimoireBackupPreview, 'totals' | 'document'>>
  previewFingerprint?: string
}

/**
 * A Grimoire backup preview envelope. By default a complete merge of a backup that names the
 * owner's account: three copies, one to add, one to update, one unchanged, with one warning.
 */
export function backupPreview({
  mode = 'merge',
  complete = true,
  account = 'same',
  source = 'web',
  document,
  totals = {},
  section = {},
  previewFingerprint = fingerprint,
}: BackupPreviewParts = {}): CollectionImportPreview {
  return {
    format: 'grimoire-backup',
    mode,
    complete,
    previewFingerprint,
    sourceHash: 'c'.repeat(64),
    manaBoxCsv: null,
    grimoireBackup: {
      document:
        document === undefined ? { version: 1, exportedAt: '2026-12-08T12:00:00Z', source, account, copies: 3 } : document,
      totals: {
        copiesRead: 3,
        copiesToCreate: 1,
        copiesToUpdate: 1,
        copiesUnchanged: 1,
        copiesKeptNewer: 0,
        copiesSkipped: 0,
        copiesToDelete: 0,
        ...totals,
      },
      issueCounts: [{ severity: 'warning', code: 'print_not_in_catalog', count: 1 }],
      issues: [backupIssue()],
      issuesTruncated: false,
      changes: [backupChange(), backupChange({ action: 'update', name: 'Counterspell', setCode: null, collectorNumber: null })],
      changesTruncated: false,
      ...section,
    },
  }
}

/** A backup refused by a file-level issue before any row was read. */
export function refusedBackupPreview(code = 'newer_version', message = 'This backup was made by a newer version of Grimoire. Update Grimoire, then try again.') {
  return backupPreview({
    complete: false,
    document: null,
    totals: { copiesRead: 0, copiesToCreate: 0, copiesToUpdate: 0, copiesUnchanged: 0 },
    section: {
      issueCounts: [{ severity: 'error', code, count: 1 }],
      issues: [backupIssue({ severity: 'error', code, index: null, copyId: null, message })],
      changes: [],
    },
  })
}

export function backupApplied(counts: Partial<Record<'copiesCreated' | 'copiesUpdated' | 'copiesDeleted', number>> = {}) {
  return {
    format: 'grimoire-backup',
    manaBoxCsv: null,
    grimoireBackup: {
      copiesCreated: 1,
      copiesUpdated: 1,
      copiesDeleted: 0,
      copiesUnchanged: 1,
      copiesKeptNewer: 0,
      copiesSkipped: 0,
      ...counts,
    },
  }
}
