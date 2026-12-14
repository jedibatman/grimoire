// The `copies` table of migration 0001_copies (design, Interfaces): its CHECK constraints
// refuse a bad row from any writer, and the store is a WAL file that is never erased.
import Foundation
import GRDB
import Testing
@testable import GrimoireData

struct CopiesTableTests {
    private static let validRow: [String: DatabaseValue] = [
        "id": "6f9619ff-8b86-d011-b42d-00c04fc964ff".databaseValue,
        "game": "mtg".databaseValue,
        "name": "Lightning Bolt".databaseValue,
        "set_code": "LEA".databaseValue,
        "collector_number": "161".databaseValue,
        "catalog_print_id": "ab04b5a3-0e2e-4bb0-b3e1-6c3b2b5e9f10".databaseValue,
        "finish": "nonfoil".databaseValue,
        "condition": "near_mint".databaseValue,
        "notes": "binder 2".databaseValue,
        "inserted_at": "2026-12-08T10:15:30Z".databaseValue,
        "updated_at": "2026-12-08T10:15:30Z".databaseValue,
    ]

    private static func insert(_ changes: [String: DatabaseValue]) throws {
        let database = try UserDatabase.inMemory()
        let row = validRow.merging(changes) { $1 }
        let columns = row.keys.sorted()
        try database.writer.write { db in
            try db.execute(
                sql: "INSERT INTO copies (\(columns.joined(separator: ", "))) VALUES (\(columns.map { _ in "?" }.joined(separator: ", ")))",
                arguments: StatementArguments(columns.map { row[$0]! }))
        }
    }

    @Test func theValidRowIsAccepted() throws {
        try Self.insert([:])
    }

    private static let badValues: [(String, DatabaseValue)] = [
        ("id", "6F9619FF-8B86-D011-B42D-00C04FC964FF".databaseValue),
        ("id", "6f9619ff".databaseValue),
        ("game", "".databaseValue),
        ("game", "magic".databaseValue),
        ("game", "MTG".databaseValue),
        ("name", "".databaseValue),
        ("name", String(repeating: "a", count: 256).databaseValue),
        ("set_code", "lea".databaseValue),
        ("set_code", "".databaseValue),
        ("collector_number", "".databaseValue),
        ("catalog_print_id", "AB04B5A3-0E2E-4BB0-B3E1-6C3B2B5E9F10".databaseValue),
        ("notes", "".databaseValue),
        ("notes", String(repeating: "a", count: 256).databaseValue),
        ("finish", "shiny".databaseValue),
        ("condition", "played".databaseValue),
        ("inserted_at", "2026-12-08T10:15:30.120Z".databaseValue),
        ("updated_at", "2026-12-08 10:15:30".databaseValue),
        // SQLite's length() stops at a NUL, so a NUL would let a long value past the limit.
        ("game", ("m" + "\u{0}" + String(repeating: "m", count: 300)).databaseValue),
        ("name", ("B" + "\u{0}" + String(repeating: "b", count: 300)).databaseValue),
        ("set_code", ("L" + "\u{0}" + String(repeating: "L", count: 300)).databaseValue),
        ("collector_number", ("1" + "\u{0}" + String(repeating: "1", count: 300)).databaseValue),
        ("notes", ("n" + "\u{0}" + String(repeating: "n", count: 300)).databaseValue),
        ("name", "Bo\u{0}lt".databaseValue),
        // The same for the fixed-length columns, whose CHECKs read length() and GLOB.
        ("id", "6f9619ff-8b86-d011-b42d-00c04fc964ff\u{0}x".databaseValue),
        ("catalog_print_id", "ab04b5a3-0e2e-4bb0-b3e1-6c3b2b5e9f10\u{0}x".databaseValue),
        ("inserted_at", "2026-12-08T10:15:30Z\u{0}x".databaseValue),
        ("updated_at", "2026-12-08T10:15:30Z\u{0}x".databaseValue),
        ("name", DatabaseValue.null),
        ("finish", DatabaseValue.null),
    ]

    @Test(arguments: badValues)
    func checkRefusesABadValue(_ column: String, _ value: DatabaseValue) {
        #expect(throws: DatabaseError.self) { try Self.insert([column: value]) }
    }

    @Test func limitsCountCharactersNotBytes() throws {
        try Self.insert(["name": String(repeating: "é", count: 255).databaseValue])
        try Self.insert(["notes": String(repeating: "é", count: 255).databaseValue])
    }

    @Test(arguments: ["mtg", "pokemon", "lorcana", "yugioh", "other"])
    func everyGameTheWebAcceptsIsAccepted(_ game: String) throws {
        try Self.insert(["game": game.databaseValue])
    }

    @Test func theStoredOnlyUnknownFinishIsAccepted() throws {
        try Self.insert(["finish": "unknown".databaseValue])
    }

    @Test func gameAndConditionTakeTheWebsDefaults() throws {
        let database = try UserDatabase.inMemory()
        let values = try database.writer.write { db in
            try db.execute(sql: """
                INSERT INTO copies (id, name, finish, inserted_at, updated_at)
                VALUES ('6f9619ff-8b86-d011-b42d-00c04fc964ff', 'Bolt', 'foil', '2026-12-08T10:15:30Z', '2026-12-08T10:15:30Z')
                """)
            return try Row.fetchOne(db, sql: "SELECT game, condition FROM copies").map { row -> [String?] in
                [row["game"], row["condition"]]
            }
        }
        #expect(values == ["mtg", "near_mint"])
    }

    @Test func aSavedCopyFetchesEqual() async throws {
        let database = try UserDatabase.inMemory()
        let copy = CopyFixture.copy(
            setCode: nil, collectorNumber: nil, catalogPrintID: UUID(), finish: .unknown, condition: .damaged,
            notes: "Signed").normalized()
        try await database.writer.write { try copy.insert($0) }
        let fetched = try await database.writer.read { try Copy.fetchOne($0, key: copy.id) }
        #expect(fetched == copy)
    }

    @Test func theFileIsInWALMode() async throws {
        let folder = try TemporaryFolder()
        let database = try UserDatabase(url: folder.url.appending(path: "user.sqlite"))
        let mode = try await database.writer.read { try String.fetchOne($0, sql: "PRAGMA journal_mode") }
        #expect(mode == "wal")
        #expect(database.writer is DatabasePool)
    }

    @Test func theMigratorNeverErasesOnASchemaChange() {
        #expect(UserDatabase.migrator(for: UserDatabaseMigrations.all).eraseDatabaseOnSchemaChange == false)
    }
}
