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

/// Timestamps as the web stores them: UTC text `YYYY-MM-DDTHH:MM:SSZ`, whole seconds.
public enum Timestamp {
    private static let calendar: Calendar = {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(identifier: "UTC")!
        return calendar
    }()

    /// The date's text, truncated to the whole second.
    public static func string(from date: Date) -> String {
        let parts = calendar.dateComponents([.year, .month, .day, .hour, .minute, .second], from: wholeSeconds(date))
        return String(
            format: "%04ld-%02ld-%02ldT%02ld:%02ld:%02ldZ",
            parts.year ?? 0, parts.month ?? 0, parts.day ?? 0, parts.hour ?? 0, parts.minute ?? 0, parts.second ?? 0)
    }

    /// The date the text names, or nil when the text is not exactly that form or names no real time.
    public static func date(from string: String) -> Date? {
        let digits = Array(string.utf8)
        guard digits.count == 20 else { return nil }
        for (index, byte) in digits.enumerated() {
            let expected: UInt8? = switch index {
            case 4, 7: UInt8(ascii: "-")
            case 10: UInt8(ascii: "T")
            case 13, 16: UInt8(ascii: ":")
            case 19: UInt8(ascii: "Z")
            default: nil
            }
            if let expected {
                guard byte == expected else { return nil }
            } else {
                guard (UInt8(ascii: "0")...UInt8(ascii: "9")).contains(byte) else { return nil }
            }
        }
        func number(_ range: Range<Int>) -> Int {
            digits[range].reduce(0) { $0 * 10 + Int($1 - UInt8(ascii: "0")) }
        }
        let parts = DateComponents(
            year: number(0..<4), month: number(5..<7), day: number(8..<10),
            hour: number(11..<13), minute: number(14..<16), second: number(17..<19))
        // A field out of range (a 30 February, hour 24) rolls over; the round trip refuses it.
        guard let date = calendar.date(from: parts), Self.string(from: date) == string else { return nil }
        return date
    }

    /// The date with its fraction of a second dropped (toward the earlier second).
    public static func wholeSeconds(_ date: Date) -> Date {
        Date(timeIntervalSince1970: date.timeIntervalSince1970.rounded(.down))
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
