// Usage events (design, Decision 9). An event is a struct conforming to UsageEvent, and its
// payload is built through EventPayload, whose setters take only integers, finite numbers,
// booleans, and tokens from a fixed list: there is no setter for an arbitrary String, so a
// card name, query, or note cannot be logged without changing this package.
import Foundation

/// An event's name, matching `^[a-z][a-z0-9_]{0,63}$`.
public struct EventName: RawRepresentable, Hashable, Sendable, ExpressibleByStringLiteral {
    public let rawValue: String

    public init(rawValue: String) {
        self.rawValue = rawValue
    }

    public init(stringLiteral value: String) {
        self.init(rawValue: value)
    }

    var isValid: Bool { EventLimits.matchesPattern(rawValue, maxLength: EventLimits.nameLength) }
}

/// A payload value from a fixed list: a `String`-backed enum whose raw values match
/// `^[a-z][a-z0-9_]{0,31}$`.
public protocol EventToken: RawRepresentable, CaseIterable, Sendable where RawValue == String {}

/// An event's payload: at most 8 keys matching `^[a-z][a-z0-9_]{0,31}$`, encoded as one JSON
/// object with sorted keys of at most 512 bytes. A key or token outside the pattern, a token
/// that is not one of its type's cases, or a non-finite number is not stored and leaves the
/// payload invalid, so the event is dropped.
public struct EventPayload: Sendable, Equatable, Encodable {
    enum Value: Sendable, Equatable {
        case int(Int), number(Double), bool(Bool), token(String)
    }

    private(set) var values: [String: Value] = [:]
    private var malformed = false

    public init() {}

    public mutating func set(_ key: String, _ value: Int) {
        store(key, .int(value), valid: true)
    }

    /// A non-finite value invalidates the event.
    public mutating func set(_ key: String, _ value: Double) {
        store(key, .number(value), valid: value.isFinite)
    }

    public mutating func set(_ key: String, _ value: Bool) {
        store(key, .bool(value), valid: true)
    }

    /// A value that is not one of `T.allCases`, or whose raw value is outside the pattern,
    /// invalidates the event. A type whose `allCases` is computed from free text could still
    /// pass; review keeps every `EventToken` a fixed enum in this package (design, Decision 9).
    public mutating func set<T: EventToken>(_ key: String, _ value: T) {
        let raw = value.rawValue
        let listed = T.allCases.contains { $0.rawValue == raw }
        store(key, .token(raw), valid: listed && EventLimits.matchesPattern(raw, maxLength: EventLimits.keyLength))
    }

    /// The keys, sorted.
    public var keys: [String] { values.keys.sorted() }

    public func encode(to encoder: any Encoder) throws {
        var container = encoder.container(keyedBy: Key.self)
        for (key, value) in values {
            switch value {
            case .int(let int): try container.encode(int, forKey: Key(key))
            case .number(let number): try container.encode(number, forKey: Key(key))
            case .bool(let bool): try container.encode(bool, forKey: Key(key))
            case .token(let token): try container.encode(token, forKey: Key(key))
            }
        }
    }

    /// The JSON object text, with sorted keys.
    func jsonText() throws -> String {
        String(decoding: try EventJSON.encoder.encode(self), as: UTF8.self)
    }

    var isValid: Bool {
        guard !malformed, values.count <= EventLimits.payloadKeys, let text = try? jsonText() else { return false }
        return text.utf8.count <= EventLimits.payloadBytes
    }

    private mutating func store(_ key: String, _ value: Value, valid: Bool) {
        guard valid, EventLimits.matchesPattern(key, maxLength: EventLimits.keyLength) else {
            malformed = true
            return
        }
        values[key] = value
    }

    private struct Key: CodingKey {
        let stringValue: String
        var intValue: Int? { nil }
        init(_ string: String) { stringValue = string }
        init?(stringValue: String) { self.stringValue = stringValue }
        init?(intValue: Int) { nil }
    }
}

/// A usage event. Only the app target records events; packages return results.
public protocol UsageEvent: Sendable {
    static var name: EventName { get }
    static var schemaVersion: Int { get }
    var payload: EventPayload { get }
}

extension UsageEvent {
    public static var schemaVersion: Int { 1 }

    /// Whether the log may store the event: its name, schema version, and payload are valid.
    var isValid: Bool { Self.name.isValid && Self.schemaVersion >= 1 && payload.isValid }
}

/// The limits in the design's Usage Log Limits table.
enum EventLimits {
    static let nameLength = 64
    static let keyLength = 32
    static let payloadKeys = 8
    static let payloadBytes = 512

    /// Whether `text` matches `^[a-z][a-z0-9_]{0,maxLength-1}$`.
    static func matchesPattern(_ text: String, maxLength: Int) -> Bool {
        let bytes = Array(text.utf8)
        guard let first = bytes.first, bytes.count <= maxLength, (UInt8(ascii: "a")...UInt8(ascii: "z")).contains(first) else {
            return false
        }
        return bytes.allSatisfy { byte in
            (UInt8(ascii: "a")...UInt8(ascii: "z")).contains(byte)
                || (UInt8(ascii: "0")...UInt8(ascii: "9")).contains(byte)
                || byte == UInt8(ascii: "_")
        }
    }
}

/// The JSON encoder for payloads and exports: sorted keys, no escaped slashes.
enum EventJSON {
    static var encoder: JSONEncoder {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys, .withoutEscapingSlashes]
        return encoder
    }
}
