// Reads and inserts of `copies` rows inside a change's transaction (design, Decision 13). Ids
// and print ids are stored as lower-case text, never as GRDB's default UUID blobs. Updates go
// only through Timestamps.rewriteCopies.
import Foundation
import GRDB
import GrimoireData

/// The eight grouping fields of a copy (`collection-management` "Per-Copy Persistence And Exact Grouping").
struct CopyFields: Sendable, Equatable {
    var game: String, name: String, setCode: String?, collectorNumber: String?
    var catalogPrintID: UUID?, finish: Finish, condition: Condition, notes: String?

    init(
        game: String, name: String, setCode: String?, collectorNumber: String?, catalogPrintID: UUID?,
        finish: Finish, condition: Condition, notes: String?
    ) {
        self.game = game
        self.name = name
        self.setCode = setCode
        self.collectorNumber = collectorNumber
        self.catalogPrintID = catalogPrintID
        self.finish = finish
        self.condition = condition
        self.notes = notes
    }

    init(_ copy: Copy) {
        self.init(
            game: copy.game, name: copy.name, setCode: copy.setCode, collectorNumber: copy.collectorNumber,
            catalogPrintID: copy.catalogPrintID, finish: copy.finish, condition: copy.condition, notes: copy.notes)
    }

    /// An MTG copy of `print`, every value normalized by `Copy.normalized()`.
    static func forPrint(_ print: EffectivePrint, finish: Finish, condition: Condition, notes: String?) -> CopyFields {
        CopyFields(
            game: "mtg", name: print.base.name, setCode: print.base.setCode,
            collectorNumber: print.base.collectorNumber, catalogPrintID: print.id, finish: finish, condition: condition,
            notes: notes
        ).normalized()
    }

    /// Notes as the web normalizes them: trimmed, and a blank text is none.
    static func normalizedNotes(_ notes: String?) -> String? {
        CopyFields(
            game: "mtg", name: "", setCode: nil, collectorNumber: nil, catalogPrintID: nil, finish: .nonfoil,
            condition: .nearMint, notes: notes
        ).normalized().notes
    }

    /// Every value normalized by `Copy.normalized()`, the one normalization (change 1).
    func normalized() -> CopyFields {
        CopyFields(copy(id: UUID(), at: .distantPast).normalized())
    }

    /// Takes `print`'s catalog identity: game `mtg`, its name, set code, collector number, and id.
    mutating func takeIdentity(of print: EffectivePrint) {
        let identity = Self.forPrint(print, finish: finish, condition: condition, notes: nil)
        game = identity.game
        name = identity.name
        setCode = identity.setCode
        collectorNumber = identity.collectorNumber
        catalogPrintID = identity.catalogPrintID
    }

    /// Throws `fieldTooLong` when name, set code, collector number, or notes passes 255
    /// characters (code points, as the web and SQLite's `length` count them).
    func checkLengths() throws {
        let texts: [(String, String?)] = [
            ("name", name), ("set_code", setCode), ("collector_number", collectorNumber), ("notes", notes),
        ]
        for (field, text) in texts where (text?.unicodeScalars.count ?? 0) > CollectionLimits.textLength {
            throw CollectionError.fieldTooLong(field)
        }
    }

    func copy(id: UUID, at date: Date) -> Copy {
        Copy(
            id: id, game: game, name: name, setCode: setCode, collectorNumber: collectorNumber,
            catalogPrintID: catalogPrintID, finish: finish, condition: condition, notes: notes,
            insertedAt: date, updatedAt: date)
    }

    /// game, name, set code, collector number, print id, finish, condition, notes: the order
    /// of the eight columns in `CopyRows.insert` and `Timestamps.rewriteCopies`.
    var columnValues: [(any DatabaseValueConvertible)?] {
        [game, name, setCode, collectorNumber, catalogPrintID.map(CopyRows.text), finish.rawValue, condition.rawValue,
         notes]
    }
}

enum CopyRows {
    static func text(_ id: UUID) -> String { id.uuidString.lowercased() }

    /// The copy with `id`, or nil.
    static func copy(_ db: Database, id: UUID) throws -> Copy? {
        try CollectionService.fetchCopies(db, where: "id = ?", arguments: [text(id)]).first
    }

    /// The copies whose eight fields equal `fields` exactly: SQLite compares text by its bytes,
    /// as grouping does, and `IS` matches a null to a null.
    static func group(_ db: Database, of fields: CopyFields) throws -> [Copy] {
        try CollectionService.fetchCopies(
            db,
            where: """
                game = ? AND name = ? AND set_code IS ? AND collector_number IS ? AND catalog_print_id IS ?
                  AND finish = ? AND condition = ? AND notes IS ?
                """,
            arguments: StatementArguments(fields.columnValues))
    }

    /// Inserts one copy per id with `fields` as given and both timestamps at `date`'s whole second.
    static func insert(_ db: Database, ids: [UUID], fields: CopyFields, at date: Date) throws {
        let statement = try db.cachedStatement(sql: """
            INSERT INTO copies (id, game, name, set_code, collector_number, catalog_print_id, finish, condition, notes,
              inserted_at, updated_at)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
            """)
        let values = fields.columnValues
        let time = Timestamp.string(from: date)
        for id in ids {
            try statement.execute(arguments: [text(id)] + StatementArguments(values) + [time, time])
        }
    }

    /// Deletes the copies in `ids`.
    static func delete(_ db: Database, ids: [UUID]) throws {
        let statement = try db.cachedStatement(sql: "DELETE FROM copies WHERE id = ?")
        for id in ids {
            try statement.execute(arguments: [text(id)])
        }
    }

    /// The owner's copies of `printID`, in any finish and condition.
    static func printCopyCount(_ db: Database, printID: UUID) throws -> Int {
        try Int.fetchOne(db, sql: "SELECT count(*) FROM copies WHERE catalog_print_id = ?", arguments: [text(printID)]) ?? 0
    }

    /// The lowest of `ids` in lower-case text order, the web's representative of a create.
    static func lowest(_ ids: [UUID]) -> UUID? {
        ids.min { text($0) < text($1) }
    }

    /// `ids` sorted by lower-case text.
    static func sortedByText(_ ids: [UUID]) -> [UUID] {
        ids.map { (text($0), $0) }.sorted { $0.0 < $1.0 }.map(\.1)
    }
}
