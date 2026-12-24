// The inputs and answers of the collection's changes (design, Decisions 13 to 16, and
// Interfaces Produced): the add path, group and copy edits, Undo, and owned counts.
import Foundation
import GrimoireData

/// The surface an add came from; the caller passes it to the `copy_added` event, and the
/// service stores nothing of it.
public enum CopySource: String, Sendable, CaseIterable { case search, quickAdd = "quick_add", collection, scan, `import` }

/// What a new copy is a copy of: a catalog print, or the exact identity of an existing copy (Add One More).
public enum CopyIdentity: Sendable, Equatable { case print(UUID); case sameAs(copyID: UUID) }

/// The finish of a print add: the print's default, exactly this one (refused when the print
/// lacks it), or this one when the print offers it and else the default, reported as a fallback.
public enum FinishChoice: Sendable, Equatable { case printDefault; case exactly(Finish); case preferred(Finish) }

public struct AddCopiesRequest: Sendable, Equatable {
    public let identity: CopyIdentity
    public let finish: FinishChoice
    public let condition: Condition
    public let notes: String?
    public let count: Int
    public let source: CopySource

    /// `finish`, `condition`, and `notes` apply to a `.print` identity; `.sameAs` ignores them.
    public init(
        identity: CopyIdentity, finish: FinishChoice = .printDefault, condition: Condition = .nearMint,
        notes: String? = nil, count: Int = 1, source: CopySource
    ) {
        self.identity = identity
        self.finish = finish
        self.condition = condition
        self.notes = notes
        self.count = count
        self.source = source
    }
}

public struct AddCopiesResult: Sendable, Equatable {
    public let addedCopyIDs: [UUID]            // sorted by lower-case text
    public let group: CollectionGroup          // the resulting group, under the lowest added id
    public let printCopyCount: Int?            // owner's copies of the print in any finish; nil without a print
    public let finish: Finish, finishFellBack: Bool
}

/// A partial group edit: a nil field is left as it is. `notes` is `.some(nil)` to clear the notes.
public struct GroupChanges: Sendable, Equatable {
    public var printID: UUID?; public var finish: Finish?; public var condition: Condition?
    public var notes: String??; public var copies: Int?

    public init(
        printID: UUID? = nil, finish: Finish? = nil, condition: Condition? = nil, notes: String?? = nil,
        copies: Int? = nil
    ) {
        self.printID = printID
        self.finish = finish
        self.condition = condition
        self.notes = notes
        self.copies = copies
    }
}

/// A partial edit of one copy: a nil field is left as it is. `notes` is `.some(nil)` to clear the notes.
public struct CopyChanges: Sendable, Equatable {
    public var printID: UUID?; public var finish: Finish?; public var condition: Condition?; public var notes: String??

    public init(printID: UUID? = nil, finish: Finish? = nil, condition: Condition? = nil, notes: String?? = nil) {
        self.printID = printID
        self.finish = finish
        self.condition = condition
        self.notes = notes
    }
}

/// The copies a form, sheet, or confirmation was shown for, and the print id stored on them. An
/// import can commit while one is open; a change that names what it was shown for is refused
/// when that is no longer so (change add-ios-collection-portability, Decision 18).
public struct ShownCopies: Sendable, Equatable {
    public let copyIDs: Set<UUID>
    /// As stored, also when the catalog lacks the print; never the id of a print it resolved.
    public let catalogPrintID: UUID?

    public init(copyIDs: Set<UUID>, catalogPrintID: UUID?) {
        self.copyIDs = copyIDs
        self.catalogPrintID = catalogPrintID
    }

    public init(_ group: CollectionGroup) {
        self.init(copyIDs: Set(group.copies.map(\.id)), catalogPrintID: group.catalogPrintID)
    }
}

/// Undo's counts: listed copies removed, kept because edited since the add, and naming no copy.
public struct UndoOutcome: Sendable, Equatable { public let removed: Int, changed: Int, missing: Int }

/// The owner's copies of one Oracle card, in total and by print id, counting only prints in this catalog.
public struct OwnedCount: Sendable, Equatable { public let copies: Int; public let byPrint: [UUID: Int] }

/// Why a change was refused; a refused change writes nothing.
/// `fieldTooLong` names the web's field: `name`, `set_code`, `collector_number`, or `notes`.
/// `groupChanged`: the copies or their print are no longer the `ShownCopies` the change expects.
public enum CollectionError: Error, Equatable {
    case printNotFound, printRequired, finishNotOffered(Finish), unknownFinishNotAllowed
    case invalidCount, fieldTooLong(String), notFound, batchTooLarge, catalogUnavailable, groupChanged
}

enum CollectionLimits {
    static let copiesPerChange = 1...5_000
    static let copiesPerBatch = 25_000
    static let textLength = 255
}
