// What a backup file holds and what an import of it would do (design, Interfaces).
//
// An apply is refused when the plan rebuilt under the write lock differs from the previewed
// one, so equality here must be exact: a card name respelled with other code points is a change
// even when Swift's `==` calls the two texts equal. The records that hold a `Copy` therefore
// compare it with `isSame(as:)`. The other texts are ASCII, checked as they are read.
import Foundation
import GrimoireData

public enum BackupMode: String, Sendable, CaseIterable { case merge, replace }

/// What stops the whole file, in the order checked.
public enum BackupFileIssue: String, Sendable, CaseIterable {
    case fileTooLarge = "file_too_large", invalidEncoding = "invalid_encoding", malformedJSON = "malformed_json",
         unsupportedFormat = "unsupported_format", newerVersion = "newer_version",
         unsupportedVersion = "unsupported_version", invalidDocument = "invalid_document",
         tooManyCopies = "too_many_copies", duplicateCopyID = "duplicate_copy_id",
         noImportableCopies = "no_importable_copies", rowErrorsBlockReplace = "row_errors_block_replace"
}

/// What skips a row, in the order checked.
public enum BackupRowError: String, Sendable, CaseIterable {
    case invalidCopy = "invalid_copy", invalidID = "invalid_id", invalidGame = "invalid_game", invalidName = "invalid_name",
         invalidSetCode = "invalid_set_code", invalidCollectorNumber = "invalid_collector_number",
         invalidPrintID = "invalid_print_id", printGameMismatch = "print_game_mismatch", invalidFinish = "invalid_finish",
         invalidCondition = "invalid_condition", invalidNotes = "invalid_notes", invalidTimestamp = "invalid_timestamp"
}

/// What a valid row may warn of, in the order a row carries them.
public enum BackupRowWarning: String, Sendable, CaseIterable {
    case printNotInCatalog = "print_not_in_catalog", identityFromCatalog = "identity_from_catalog",
         finishNotOffered = "finish_not_offered", futureTimestamp = "future_timestamp",
         sameTimeDiffers = "same_time_differs", printLinkRemoved = "print_link_removed"
}

public enum BackupRowAction: String, Sendable { case create, update, unchanged, keptNewer = "kept_newer", skipped }

// A read file

public struct BackupHeader: Sendable, Equatable {
    public let version: Int, exportedAt: String, source: String
    public let account: UUID?   // nil: the file names none
    public let copyCount: Int
}

/// One element of `copies`: its copy, or its first error.
public struct BackupReadRow: Sendable, Equatable {
    public let index: Int, copyID: UUID?   // the id when it is readable, also beside a later error
    public let copy: Copy?                 // normalized values as read; nil when the row has an error
    public let error: BackupRowError?

    public static func == (a: BackupReadRow, b: BackupReadRow) -> Bool {
        a.index == b.index && a.copyID == b.copyID && a.error == b.error && Copy.isSame(a.copy, b.copy)
    }
}

public struct BackupDocument: Sendable, Equatable {
    public let header: BackupHeader?                // nil after file issues 1 to 7
    public let fileIssue: BackupFileIssue?          // only issues 1 to 9
    public let fileIssueDetails: [String: String]   // "copyId" for duplicate_copy_id, else empty
    /// The length of `copies` once the format check passes and it is an array, even after a
    /// later file issue; else 0.
    public let copiesRead: Int
    public let rows: [BackupReadRow]                // empty after any file issue
}

// A plan

public struct BackupRowIssue: Sendable, Equatable {
    public let warning: BackupRowWarning, details: [String: String]
}

public struct BackupPlannedRow: Sendable, Equatable {
    public let index: Int, copyID: UUID?, action: BackupRowAction
    public let restoredCopyID: UUID?        // the row's id; nil when skipped, or inserted under a fresh id
    /// The values a create or update writes; nil otherwise. Its id is only a placeholder when
    /// `restoredCopyID` is nil, so whatever writes a copy takes it from `copyToWrite(newID:)`,
    /// never from here.
    public let written: Copy?
    public let error: BackupRowError?
    public let warnings: [BackupRowIssue]   // in the order of BackupRowWarning

    /// The copy to insert or update, under its restored id, or under a new one when it has none;
    /// nil for a row that writes nothing. A row that has no restored id gets another id each call.
    func copyToWrite(newID: () throws -> UUID) rethrows -> Copy? {
        guard var copy = written else { return nil }
        copy.id = try restoredCopyID ?? newID()
        return copy
    }

    public static func == (a: BackupPlannedRow, b: BackupPlannedRow) -> Bool {
        a.index == b.index && a.copyID == b.copyID && a.action == b.action && a.restoredCopyID == b.restoredCopyID
            && a.error == b.error && a.warnings == b.warnings && Copy.isSame(a.written, b.written)
    }
}

public struct BackupTotals: Sendable, Equatable {
    public let copiesRead, copiesToCreate, copiesToUpdate, copiesUnchanged, copiesKeptNewer, copiesSkipped, copiesToDelete: Int
}

/// Whose copy ids the file holds, as far as the phone can tell (design, Decision 16).
public enum BackupAccountMatch: String, Sendable { case same, noAccount = "none", other }

/// What an apply does to the account the phone follows.
public enum BackupAccountChange: String, Sendable { case keeps, binds, moves, unbinds }

public struct BackupPlan: Sendable, Equatable {
    public let mode: BackupMode, complete: Bool, header: BackupHeader?
    public let boundAccount: UUID?                   // the marker the phone followed when this was planned
    public let accountMatch: BackupAccountMatch?     // nil without a header
    public let accountChange: BackupAccountChange    // keeps when incomplete
    public let fileIssue: BackupFileIssue?
    public let fileIssueDetails: [String: String]
    public let rows: [BackupPlannedRow], deletions: [UUID]   // deletions in CopyID.ordered order
    public let totals: BackupTotals
}

extension Copy {
    /// Whether every member is equal, its texts code point by code point. The texts come first:
    /// `==` normalizes two that differ and are not ASCII, which is slow.
    func isSame(as other: Copy) -> Bool {
        PortabilityText.isSame(name, other.name) && PortabilityText.isSame(setCode, other.setCode)
            && PortabilityText.isSame(collectorNumber, other.collectorNumber) && PortabilityText.isSame(notes, other.notes)
            && PortabilityText.isSame(game, other.game) && self == other
    }

    static func isSame(_ a: Copy?, _ b: Copy?) -> Bool {
        switch (a, b) {
        case (nil, nil): true
        case let (a?, b?): a.isSame(as: b)
        default: false
        }
    }
}
