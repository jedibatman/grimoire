// One physical copy and its value types (design, Decision 8): the web's `public.cards`
// fields without `user_id` and `quantity`, stored in `user.sqlite`'s `copies` table.
import Foundation
import GRDB

/// A copy's finish. `unknown` is stored only, as the web stores it.
public enum Finish: String, Codable, Sendable, CaseIterable { case nonfoil, foil, etched, unknown }

/// A copy's condition, with the web's stored tokens.
public enum Condition: String, Codable, Sendable, CaseIterable {
    case mint, nearMint = "near_mint", lightPlayed = "light_played",
         moderatelyPlayed = "moderately_played", heavilyPlayed = "heavily_played", damaged
}

/// Timestamps as the web stores them: UTC text `YYYY-MM-DDTHH:MM:SSZ`, whole seconds, years
/// 0001 to 9999 of the proleptic Gregorian calendar (design of
/// add-ios-collection-portability, Decision 17). The arithmetic is here because Foundation's
/// calendars switch to Julian dates before 15 October 1582.
public enum Timestamp {
    private static let secondsPerDay = 86_400
    /// `0001-01-01T00:00:00Z` and `9999-12-31T23:59:59Z`, in seconds from 1970.
    private static let firstSecond = -62_135_596_800
    private static let lastSecond = 253_402_300_799
    /// The days from 1 March of year 0, where `dayNumber` starts, to 1 January 1970.
    private static let daysTo1970 = 719_468

    /// The date's text, truncated to the whole second. A date outside years 0001 to 9999 gives
    /// the nearest end of that range, and one that is not a number gives its start, so
    /// `date(from:)` reads every text this gives.
    public static func string(from date: Date) -> String {
        let interval = date.timeIntervalSince1970.rounded(.down)
        let seconds = if interval >= Double(lastSecond) {
            lastSecond
        } else if interval > Double(firstSecond) {
            Int(interval)
        } else {
            firstSecond
        }
        let sinceYearZero = seconds + daysTo1970 * secondsPerDay   // positive from year 0001 on
        let (year, month, day) = civilDate(dayNumber: sinceYearZero / secondsPerDay)
        let second = sinceYearZero % secondsPerDay
        return String(unsafeUninitializedCapacity: 20) { text in
            func write(_ value: Int, width: Int, at start: Int, then separator: Unicode.Scalar) {
                var rest = value
                for index in (start..<start + width).reversed() {
                    text[index] = UInt8(ascii: "0") + UInt8(rest % 10)
                    rest /= 10
                }
                text[start + width] = UInt8(ascii: separator)
            }
            write(year, width: 4, at: 0, then: "-")
            write(month, width: 2, at: 5, then: "-")
            write(day, width: 2, at: 8, then: "T")
            write(second / 3_600, width: 2, at: 11, then: ":")
            write(second / 60 % 60, width: 2, at: 14, then: ":")
            write(second % 60, width: 2, at: 17, then: "Z")
            return 20
        }
    }

    /// The date the text names, or nil when the text is not exactly that form or names no real time.
    public static func date(from string: String) -> Date? {
        let bytes = Array(string.utf8)
        guard bytes.count == 20 else { return nil }
        /// The digits of `range`, when the separator follows them.
        func number(_ range: Range<Int>, then separator: Unicode.Scalar) -> Int? {
            guard bytes[range.upperBound] == UInt8(ascii: separator) else { return nil }
            var value = 0
            for byte in bytes[range] {
                guard UInt8(ascii: "0")...UInt8(ascii: "9") ~= byte else { return nil }
                value = value * 10 + Int(byte - UInt8(ascii: "0"))
            }
            return value
        }
        guard let year = number(0..<4, then: "-"), let month = number(5..<7, then: "-"), let day = number(8..<10, then: "T"),
              let hour = number(11..<13, then: ":"), let minute = number(14..<16, then: ":"), let second = number(17..<19, then: "Z"),
              year >= 1, 1...12 ~= month, day >= 1, day <= daysIn(month: month, year: year),
              hour < 24, minute < 60, second < 60
        else { return nil }
        let days = dayNumber(year: year, month: month, day: day) - daysTo1970
        return Date(timeIntervalSince1970: TimeInterval(days * secondsPerDay + hour * 3_600 + minute * 60 + second))
    }

    /// The date with its fraction of a second dropped (toward the earlier second).
    public static func wholeSeconds(_ date: Date) -> Date {
        Date(timeIntervalSince1970: date.timeIntervalSince1970.rounded(.down))
    }

    private static func daysIn(month: Int, year: Int) -> Int {
        switch month {
        case 2: year % 4 == 0 && (year % 100 != 0 || year % 400 == 0) ? 29 : 28
        case 4, 6, 9, 11: 30
        default: 31
        }
    }

    // Days are counted from 1 March of year 0, and years from March, so that the leap day is
    // the last day of its year. 400 years hold 146,097 days, 100 hold 36,524, and 4 hold 1,461.
    // Five months from March, or from August, hold 153 days.

    private static func dayNumber(year: Int, month: Int, day: Int) -> Int {
        let marchYear = month > 2 ? year : year - 1
        let monthFromMarch = month > 2 ? month - 3 : month + 9
        return marchYear * 365 + marchYear / 4 - marchYear / 100 + marchYear / 400
            + (monthFromMarch * 153 + 2) / 5 + day - 1
    }

    private static func civilDate(dayNumber: Int) -> (year: Int, month: Int, day: Int) {
        let cycle = dayNumber / 146_097
        let dayOfCycle = dayNumber % 146_097
        // Taking out each leap day, and putting back the century ones, leaves years of 365 days.
        let yearOfCycle = (dayOfCycle - dayOfCycle / 1_460 + dayOfCycle / 36_524 - dayOfCycle / 146_096) / 365
        let dayOfYear = dayOfCycle - (yearOfCycle * 365 + yearOfCycle / 4 - yearOfCycle / 100)
        let monthFromMarch = (dayOfYear * 5 + 2) / 153
        let day = dayOfYear - (monthFromMarch * 153 + 2) / 5 + 1
        let month = monthFromMarch < 10 ? monthFromMarch + 3 : monthFromMarch - 9
        return (cycle * 400 + yearOfCycle + (month <= 2 ? 1 : 0), month, day)
    }
}

/// One physical copy; a GRDB record over `copies`.
public struct Copy: Codable, Sendable, Equatable, Identifiable, FetchableRecord, PersistableRecord {
    public static let databaseTableName = "copies"
    public static let databaseColumnEncodingStrategy = DatabaseColumnEncodingStrategy.convertToSnakeCase
    public static let databaseColumnDecodingStrategy = DatabaseColumnDecodingStrategy.convertFromSnakeCase

    public static func databaseUUIDEncodingStrategy(for column: String) -> DatabaseUUIDEncodingStrategy {
        .lowercaseString
    }

    public static func databaseDateEncodingStrategy(for column: String) -> DatabaseDateEncodingStrategy {
        .custom { Timestamp.string(from: $0) }
    }

    public static func databaseDateDecodingStrategy(for column: String) -> DatabaseDateDecodingStrategy {
        .custom { value in String.fromDatabaseValue(value).flatMap(Timestamp.date(from:)) }
    }

    public var id: UUID
    public var game: String
    public var name: String
    public var setCode: String?
    public var collectorNumber: String?
    public var catalogPrintID: UUID?
    public var finish: Finish
    public var condition: Condition
    public var notes: String?
    public var insertedAt: Date
    public var updatedAt: Date

    /// Parameters in stored-property order; `game` and `condition` default as `copies` does.
    public init(
        id: UUID, game: String = "mtg", name: String, setCode: String?, collectorNumber: String?,
        catalogPrintID: UUID?, finish: Finish, condition: Condition = .nearMint, notes: String?,
        insertedAt: Date, updatedAt: Date
    ) {
        self.id = id
        self.game = game
        self.name = name
        self.setCode = setCode
        self.collectorNumber = collectorNumber
        self.catalogPrintID = catalogPrintID
        self.finish = finish
        self.condition = condition
        self.notes = notes
        self.insertedAt = insertedAt
        self.updatedAt = updatedAt
    }

    // `catalogPrintId` is the key snake case converts back from `catalog_print_id`.
    private enum CodingKeys: String, CodingKey {
        case id, game, name, setCode, collectorNumber, catalogPrintID = "catalogPrintId", finish, condition, notes
        case insertedAt, updatedAt
    }

    /// Encodes the normalized copy, so every write through the record (insert, update, save,
    /// upsert) stores normalized values whatever the caller passed.
    public func encode(to encoder: any Encoder) throws {
        let copy = normalized()
        var container = encoder.container(keyedBy: CodingKeys.self)
        try container.encode(copy.id, forKey: .id)
        try container.encode(copy.game, forKey: .game)
        try container.encode(copy.name, forKey: .name)
        try container.encodeIfPresent(copy.setCode, forKey: .setCode)
        try container.encodeIfPresent(copy.collectorNumber, forKey: .collectorNumber)
        try container.encodeIfPresent(copy.catalogPrintID, forKey: .catalogPrintID)
        try container.encode(copy.finish, forKey: .finish)
        try container.encode(copy.condition, forKey: .condition)
        try container.encodeIfPresent(copy.notes, forKey: .notes)
        try container.encode(copy.insertedAt, forKey: .insertedAt)
        try container.encode(copy.updatedAt, forKey: .updatedAt)
    }

    /// Applies `collection-management` "Collection Field Normalization And Validation":
    /// trims name and collector number, upper-cases the set code by `TextCase.upper` (the web's
    /// `TextCaseMapping.Upcase`), and turns a blank set code, collector number, or notes into
    /// nil. Columns snake_case; UUIDs lower-case text; dates via `Timestamp`.
    /// It also truncates both timestamps to the whole second they are stored at, so a saved
    /// copy fetches equal to itself. The record's encoding applies it, so every write stores
    /// normalized values.
    public func normalized() -> Copy {
        var copy = self
        copy.insertedAt = Timestamp.wholeSeconds(insertedAt)
        copy.updatedAt = Timestamp.wholeSeconds(updatedAt)
        copy.name = Self.trimmed(name)
        copy.setCode = setCode.flatMap(Self.nonBlank).map(TextCase.upper)
        copy.collectorNumber = collectorNumber.flatMap(Self.nonBlank)
        copy.notes = notes.flatMap(Self.nonBlank)
        return copy
    }

    /// Trims the Unicode White_Space set from both ends, as the web's normalization does.
    static func trimmed(_ text: String) -> String {
        let scalars = text.unicodeScalars
        guard let first = scalars.firstIndex(where: { !$0.properties.isWhitespace }),
              let last = scalars.lastIndex(where: { !$0.properties.isWhitespace })
        else { return "" }
        return String(scalars[first...last])
    }

    private static func nonBlank(_ text: String) -> String? {
        let trimmed = trimmed(text)
        return trimmed.isEmpty ? nil : trimmed
    }
}
