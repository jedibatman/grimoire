import type { components } from './generated/schema'
import type { Immutable, ProblemBase } from './problem'

/** Why the collection is unavailable: its shape row is missing, or names another version. */
export type CollectionState = 'absent' | 'incompatible'

type Schemas = components['schemas']

/**
 * A ManaBox CSV preview envelope as the guard admits it: the generated envelope with its format
 * fixed, its `manaBoxCsv` section present, and no other section.
 */
export type CollectionManaBoxCsvPreviewEnvelope = Omit<
  Schemas['CollectionImportPreviewResponse'],
  'format' | 'manaBoxCsv' | 'grimoireBackup'
> & {
  format: 'manabox-csv'
  manaBoxCsv: Schemas['CollectionManaBoxCsvPreviewResponse']
  grimoireBackup: null
}

/**
 * A Grimoire backup preview envelope as the guard admits it: the generated envelope with its
 * format fixed, its `grimoireBackup` section present, and no other section.
 */
export type CollectionGrimoireBackupPreviewEnvelope = Omit<
  Schemas['CollectionImportPreviewResponse'],
  'format' | 'manaBoxCsv' | 'grimoireBackup'
> & {
  format: 'grimoire-backup'
  manaBoxCsv: null
  grimoireBackup: Schemas['CollectionBackupPreviewResponse']
}

/** A preview envelope of a registered import format. */
export type CollectionImportPreviewEnvelope = CollectionManaBoxCsvPreviewEnvelope | CollectionGrimoireBackupPreviewEnvelope

/** The preview envelope a `collection-import-incomplete` Problem carries, as the import preview answers it. */
export type CollectionImportIncompletePreview = Immutable<CollectionImportPreviewEnvelope>

/** The collection Problem kinds `classifyProblem` answers. */
export type CollectionProblem =
  /** The collection cannot be used (`503`); `collectionState` says why. */
  | (ProblemBase & { kind: 'collection-unavailable'; collectionState: CollectionState })
  /** A collection write met a concurrent change and was not applied (`409`); it can be retried. */
  | (ProblemBase & { kind: 'collection-conflict' })
  /** A collection import apply found the file's preview out of date (`409`). */
  | (ProblemBase & { kind: 'collection-import-stale' })
  /** The rebuilt collection import preview is incomplete (`422`); `preview` says why. */
  | (ProblemBase & { kind: 'collection-import-incomplete'; preview: CollectionImportIncompletePreview })

export const collectionProblemTypes = {
  collectionUnavailable: 'urn:grimoire:problem:collection-unavailable',
  collectionConflict: 'urn:grimoire:problem:collection-conflict',
  collectionCardNotFound: 'urn:grimoire:problem:collection-card-not-found',
  collectionImportStale: 'urn:grimoire:problem:collection-import-stale',
  collectionImportIncomplete: 'urn:grimoire:problem:collection-import-incomplete',
} as const

const collectionStates: Readonly<Record<CollectionState, true>> = {
  absent: true,
  incompatible: true,
}

export function isCollectionState(value: string | null): value is CollectionState {
  return value !== null && Object.hasOwn(collectionStates, value)
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

/** Enough of a `manaBoxCsv` section to render it: its totals, rows, and issues. */
function isManaBoxCsvSection(value: unknown): boolean {
  return isRecord(value) && isRecord(value['totals']) && Array.isArray(value['rows']) && Array.isArray(value['issues'])
}

/**
 * Enough of a `grimoireBackup` section to render it: the document (null when the read stopped
 * early), the totals, the issue counts, issues, and change groups, and both truncation flags.
 */
function isGrimoireBackupSection(value: unknown): boolean {
  return (
    isRecord(value) &&
    (value['document'] === null || isRecord(value['document'])) &&
    isRecord(value['totals']) &&
    Array.isArray(value['issueCounts']) &&
    Array.isArray(value['issues']) &&
    Array.isArray(value['changes']) &&
    typeof value['issuesTruncated'] === 'boolean' &&
    typeof value['changesTruncated'] === 'boolean'
  )
}

/**
 * Each import format's section member and the guard for it. An envelope names one of these
 * formats; that format's section is an object and every other section is null.
 */
const envelopeSections: Readonly<Record<string, { member: string; isSection: (value: unknown) => boolean }>> = {
  'manabox-csv': { member: 'manaBoxCsv', isSection: isManaBoxCsvSection },
  'grimoire-backup': { member: 'grimoireBackup', isSection: isGrimoireBackupSection },
}
const sectionMembers = ['manaBoxCsv', 'grimoireBackup'] as const

/**
 * Enough of a collection import preview envelope to render it: a known format whose section is
 * readable and whose other sections are null, the completeness, and the preview fingerprint.
 */
export function isCollectionImportEnvelope(value: unknown): value is CollectionImportPreviewEnvelope {
  if (
    !isRecord(value) ||
    typeof value['format'] !== 'string' ||
    typeof value['complete'] !== 'boolean' ||
    typeof value['previewFingerprint'] !== 'string' ||
    !Object.hasOwn(envelopeSections, value['format'])
  ) {
    return false
  }
  const section = envelopeSections[value['format']]
  return (
    section !== undefined &&
    section.isSection(value[section.member]) &&
    sectionMembers.every((member) => member === section.member || value[member] === null)
  )
}

/**
 * The typed collection write and import Problems, or `null` for any other type. A bare `409` has
 * no agreed meaning, so only the typed Problems classify; an incomplete Problem without a readable
 * envelope cannot be shown in place, so it is unexpected.
 */
export function classifyCollectionWriteProblem(
  type: string | null,
  body: Record<string, unknown>,
  base: ProblemBase,
): CollectionProblem | (ProblemBase & { kind: 'unexpected' }) | null {
  switch (type) {
    case collectionProblemTypes.collectionConflict:
      return { ...base, kind: 'collection-conflict' }
    case collectionProblemTypes.collectionImportStale:
      return { ...base, kind: 'collection-import-stale' }
    case collectionProblemTypes.collectionImportIncomplete: {
      const preview = body['preview']
      return isCollectionImportEnvelope(preview)
        ? { ...base, kind: 'collection-import-incomplete', preview }
        : { ...base, kind: 'unexpected' }
    }
    default:
      return null
  }
}
