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

    // The proleptic Gregorian calendar, years 0001 to 9999 (change add-ios-collection-portability,
    // Decision 17). Foundation's calendars switch to Julian dates before 15 October 1582.

    @Test(arguments: [
        "1500-02-29T00:00:00Z", "1700-02-29T00:00:00Z", "1900-02-29T00:00:00Z", "2025-02-29T00:00:00Z",
        "0000-01-01T00:00:00Z", "0000-12-31T23:59:59Z", "2026-00-10T00:00:00Z", "2026-13-10T00:00:00Z",
        "2026-01-00T00:00:00Z", "2026-01-32T00:00:00Z", "2026-04-31T00:00:00Z", "2024-02-30T00:00:00Z",
        "2026-12-08T10:60:00Z", "2026-12-08T10:00:60Z", "2026-12-08T10:15:3\u{FF10}Z", "+026-12-08T10:15:30Z",
        "2026-12-08T10:15:30z", "2026-12-08t10:15:30Z",
    ])
    func refusesTextThatNamesNoTime(_ text: String) {
        #expect(Timestamp.date(from: text) == nil)
    }

    @Test(arguments: [
        ("0001-01-01T00:00:00Z", -62_135_596_800), ("0004-02-29T00:00:00Z", -62_035_891_200),
        ("1582-10-05T00:00:00Z", -12_220_156_800), ("1582-10-14T23:59:59Z", -12_219_292_801),
        ("1582-10-15T00:00:00Z", -12_219_292_800), ("1969-12-31T23:59:59Z", -1), ("1970-01-01T00:00:00Z", 0),
        ("2000-02-29T00:00:00Z", 951_782_400), ("9999-12-31T23:59:59Z", 253_402_300_799),
    ])
    func readsAndWritesTheSecondTheTextNames(_ text: String, _ seconds: Int) {
        let date = Date(timeIntervalSince1970: TimeInterval(seconds))
        #expect(Timestamp.date(from: text) == date)
        #expect(Timestamp.string(from: date) == text)
    }

    @Test func everyDayFromYearOneToTheCalendarSwitchIsOneDayAfterTheLast() throws {
        var wrong: [String] = []
        var count = 0
        var previous = Date(timeIntervalSince1970: -62_135_596_800 - 86_400)
        for year in 1...1583 {
            let isLeap = year % 4 == 0 && (year % 100 != 0 || year % 400 == 0)
            for (month, days) in [31, isLeap ? 29 : 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31].enumerated() {
                for day in 1...days where year < 1583 || (month == 0 && day == 1) {
                    let text = Self.pad(year, 4) + "-" + Self.pad(month + 1, 2) + "-" + Self.pad(day, 2) + "T00:00:00Z"
                    let date = Timestamp.date(from: text)
                    if date != previous.addingTimeInterval(86_400) || date.map(Timestamp.string(from:)) != text { wrong.append(text) }
                    previous = previous.addingTimeInterval(86_400)
                    count += 1
                }
            }
        }
        #expect(wrong.count == 0, "\(wrong.prefix(5))")
        #expect(count == 577_814)
    }

    @Test func everySecondOfADayRoundTrips() {
        let start = -12_219_379_200   // 1582-10-14T00:00:00Z
        var wrong: [Int] = []
        for second in 0..<86_400 {
            let text = "1582-10-14T" + Self.pad(second / 3600, 2) + ":" + Self.pad(second / 60 % 60, 2) + ":" + Self.pad(second % 60, 2) + "Z"
            let date = Date(timeIntervalSince1970: TimeInterval(start + second))
            if Timestamp.string(from: date) != text || Timestamp.date(from: text) != date { wrong.append(second) }
        }
        #expect(wrong.isEmpty, "\(wrong.prefix(5))")
    }

    @Test func aDateBeforeYearOnePrintsTheFirstSecond() {
        let first = "0001-01-01T00:00:00Z"
        for seconds in [-62_135_596_800.5, -62_135_596_801, -62_135_769_600, -1e18, -1e300, -Double.infinity, -Double.greatestFiniteMagnitude] {
            #expect(Timestamp.string(from: Date(timeIntervalSince1970: seconds)) == first, "\(seconds)")
        }
        #expect(Timestamp.string(from: .distantPast) == first)
        // No order places it, so it takes the first second too.
        #expect(Timestamp.string(from: Date(timeIntervalSince1970: .nan)) == first)
    }

    @Test func aDateAfterYear9999PrintsTheLastSecond() {
        let last = "9999-12-31T23:59:59Z"
        for seconds in [253_402_300_799.5, 253_402_300_800, 1e18, 1e300, Double.infinity, Double.greatestFiniteMagnitude] {
            #expect(Timestamp.string(from: Date(timeIntervalSince1970: seconds)) == last, "\(seconds)")
        }
    }

    @Test func theFirstAndLastDayOfEachMonthFrom1583AreFoundationsGregorianCalendars() throws {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = try #require(TimeZone(secondsFromGMT: 0))
        var wrong: [String] = []
        for year in 1583...9999 {
            for month in 1...12 {
                let first = try #require(calendar.date(from: DateComponents(year: year, month: month, day: 1)))
                let next = try #require(calendar.date(from: DateComponents(year: year, month: month + 1, day: 1)))
                let last = next.addingTimeInterval(-1)
                let lastDay = calendar.component(.day, from: last)
                let start = Self.pad(year, 4) + "-" + Self.pad(month, 2) + "-"
                for (text, date) in [(start + "01T00:00:00Z", first), (start + Self.pad(lastDay, 2) + "T23:59:59Z", last)]
                where Timestamp.string(from: date) != text || Timestamp.date(from: text) != date {
                    wrong.append(text)
                }
            }
        }
        #expect(wrong.isEmpty, "\(wrong.prefix(5))")
    }

    private static func pad(_ value: Int, _ width: Int) -> String {
        let digits = String(value)
        return String(repeating: "0", count: width - digits.count) + digits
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
