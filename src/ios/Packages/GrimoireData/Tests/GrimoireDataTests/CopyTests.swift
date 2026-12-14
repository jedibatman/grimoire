// The copy record and its value types (design, Decision 8 and Interfaces): the web's
// finish and condition tokens, whole-second UTC timestamps, the web's field
// normalization, and how a saved copy lands in its columns.
import Foundation
import GRDB
import Testing
@testable import GrimoireData

struct TimestampTests {
    @Test func roundTripsAWholeSecondTime() throws {
        let date = try #require(Timestamp.date(from: "2026-12-08T10:15:30Z"))
        #expect(date == Date(timeIntervalSince1970: 1_796_724_930))
        #expect(Timestamp.string(from: date) == "2026-12-08T10:15:30Z")
    }

    @Test func truncatesMilliseconds() {
        let date = Date(timeIntervalSince1970: 1_796_724_930.987)
        #expect(Timestamp.string(from: date) == "2026-12-08T10:15:30Z")
        #expect(Timestamp.wholeSeconds(date) == Date(timeIntervalSince1970: 1_796_724_930))
    }

    @Test func truncatesTowardTheEarlierSecondBefore1970() {
        let date = Date(timeIntervalSince1970: -0.5)
        #expect(Timestamp.string(from: date) == "1969-12-31T23:59:59Z")
    }

    @Test(arguments: [
        "2026-12-08T10:15:30.120Z", "2026-12-08T10:15:30", "2026-12-08 10:15:30Z",
        "2026-12-08T10:15:30+00:00", "2026-02-30T10:15:30Z", "2026-12-08T24:00:00Z", "", " 2026-12-08T10:15:30Z",
    ])
    func refusesAnyOtherForm(_ text: String) {
        #expect(Timestamp.date(from: text) == nil)
    }
}

struct CopyValueTests {
    // The web's tokens: CollectionTokens in the Collection feature's casting rule.
    @Test func conditionRawValuesEqualTheWebs() {
        #expect(Condition.allCases.map(\.rawValue) == [
            "mint", "near_mint", "light_played", "moderately_played", "heavily_played", "damaged",
        ])
    }

    @Test func finishRawValuesEqualTheWebs() {
        #expect(Set(Finish.allCases.map(\.rawValue)) == ["unknown", "nonfoil", "foil", "etched"])
    }

    @Test func normalizedTrimsAndUpperCases() {
        let copy = CopyFixture.copy(
            name: " \u{3000}Lightning Bolt\t", setCode: " lea\u{00A0}", collectorNumber: "\n161 ",
            notes: "  binder 2  ")
        let normalized = copy.normalized()
        #expect(normalized.name == "Lightning Bolt")
        #expect(normalized.setCode == "LEA")
        #expect(normalized.collectorNumber == "161")
        #expect(normalized.notes == "binder 2")
        #expect(normalized.id == copy.id)
        #expect(normalized.catalogPrintID == copy.catalogPrintID)
        #expect(normalized.insertedAt == copy.insertedAt)
    }

    @Test func normalizedTruncatesTimestampsToWholeSeconds() {
        var copy = CopyFixture.copy()
        copy.insertedAt = Date(timeIntervalSince1970: 1_796_724_930.75)
        copy.updatedAt = Date(timeIntervalSince1970: 1_796_724_931.001)
        let normalized = copy.normalized()
        #expect(normalized.insertedAt == Date(timeIntervalSince1970: 1_796_724_930))
        #expect(normalized.updatedAt == Date(timeIntervalSince1970: 1_796_724_931))
    }

    @Test(arguments: ["", " ", "\t\n", "\u{2003}\u{3000}"])
    func normalizedTurnsBlankOptionalTextIntoNil(_ blank: String) {
        let normalized = CopyFixture.copy(setCode: blank, collectorNumber: blank, notes: blank).normalized()
        #expect(normalized.setCode == nil)
        #expect(normalized.collectorNumber == nil)
        #expect(normalized.notes == nil)
    }

    @Test func normalizedKeepsCharactersOutsideTheWhiteSpaceSet() {
        // The web trims the Unicode White_Space set only; a zero-width space stays.
        let normalized = CopyFixture.copy(name: "\u{200B}Bolt\u{200B}").normalized()
        #expect(normalized.name == "\u{200B}Bolt\u{200B}")
    }
}

struct CopyStorageTests {
    @Test func aNormalizedCopyWithFractionalTimesFetchesEqual() async throws {
        let database = try UserDatabase.inMemory()
        var copy = CopyFixture.copy()
        copy.insertedAt = Date(timeIntervalSince1970: 1_796_724_930.75)
        copy.updatedAt = Date(timeIntervalSince1970: 1_796_724_931.5)
        let normalized = copy.normalized()
        try await database.writer.write { try normalized.insert($0) }
        #expect(try await database.writer.read { try Copy.fetchOne($0, key: normalized.id) } == normalized)
    }

    @Test func savedCopyUsesSnakeCaseColumnsLowerCaseUUIDsAndTimestampText() async throws {
        let database = try UserDatabase.inMemory()
        let copy = CopyFixture.copy(
            id: UUID(uuidString: "6F9619FF-8B86-D011-B42D-00C04FC964FF")!,
            catalogPrintID: UUID(uuidString: "AB04B5A3-0E2E-4BB0-B3E1-6C3B2B5E9F10")!)
        try await database.writer.write { try copy.insert($0) }

        let row = try await database.writer.read { db in
            let row = try #require(try Row.fetchOne(db, sql: "SELECT * FROM copies"))
            return Dictionary(uniqueKeysWithValues: row.map { ($0, $1) })
        }
        #expect(Set(row.keys) == [
            "id", "game", "name", "set_code", "collector_number", "catalog_print_id", "finish", "condition", "notes",
            "inserted_at", "updated_at",
        ])
        #expect(row["id"] == "6f9619ff-8b86-d011-b42d-00c04fc964ff".databaseValue)
        #expect(row["catalog_print_id"] == "ab04b5a3-0e2e-4bb0-b3e1-6c3b2b5e9f10".databaseValue)
        #expect(row["set_code"] == "LEA".databaseValue)
        #expect(row["collector_number"] == "161".databaseValue)
        #expect(row["finish"] == "foil".databaseValue)
        #expect(row["condition"] == "light_played".databaseValue)
        #expect(row["notes"] == .null)
        #expect(row["inserted_at"] == "2026-12-08T10:15:30Z".databaseValue)
        #expect(row["updated_at"] == "2026-12-09T08:00:00Z".databaseValue)
    }

    /// The stored row's text values, by column; nil for NULL.
    private static func storedRow(_ database: UserDatabase) async throws -> [String: String?] {
        try await database.writer.read { db in
            let row = try #require(try Row.fetchOne(db, sql: "SELECT * FROM copies"))
            return Dictionary(uniqueKeysWithValues: row.map { ($0, String.fromDatabaseValue($1)) })
        }
    }

    @Test func anUnnormalizedCopyIsStoredNormalized() async throws {
        // Every write stores normalized values: the record's encoding applies normalized().
        let database = try UserDatabase.inMemory()
        var unnormalized = CopyFixture.copy(name: " Lightning Bolt\t", setCode: " lea ", collectorNumber: " 161 ", notes: "  ")
        unnormalized.insertedAt = Date(timeIntervalSince1970: 1_796_724_930.75)
        let copy = unnormalized
        try await database.writer.write { try copy.insert($0) }

        let row = try await Self.storedRow(database)
        #expect(row["name"] == "Lightning Bolt")
        #expect(row["set_code"] == "LEA")
        #expect(row["collector_number"] == "161")
        #expect(row["notes"] == .some(nil))
        #expect(row["inserted_at"] == "2026-12-08T10:15:30Z")
        let fetched = try await database.writer.read { try Copy.fetchOne($0, key: copy.id) }
        #expect(fetched == copy.normalized())
    }

    @Test func anUpdateStoresNormalizedValuesToo() async throws {
        let database = try UserDatabase.inMemory()
        let original = CopyFixture.copy()
        try await database.writer.write { try original.insert($0) }
        var changed = original
        changed.setCode = "m10"
        changed.notes = " "
        let update = changed
        try await database.writer.write { try update.update($0) }
        let row = try await Self.storedRow(database)
        #expect(row["set_code"] == "M10")
        #expect(row["notes"] == .some(nil))
    }
}

enum CopyFixture {
    static func copy(
        id: UUID = UUID(uuidString: "11111111-2222-3333-4444-555555555555")!,
        name: String = "Lightning Bolt",
        setCode: String? = "LEA",
        collectorNumber: String? = "161",
        catalogPrintID: UUID? = nil,
        finish: Finish = .foil,
        condition: Condition = .lightPlayed,
        notes: String? = nil
    ) -> Copy {
        Copy(
            id: id, game: "mtg", name: name, setCode: setCode, collectorNumber: collectorNumber,
            catalogPrintID: catalogPrintID, finish: finish, condition: condition, notes: notes,
            insertedAt: Timestamp.date(from: "2026-12-08T10:15:30Z")!,
            updatedAt: Timestamp.date(from: "2026-12-09T08:00:00Z")!)
    }
}
