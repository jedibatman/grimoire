// Reads comma-separated text as the web's CollectionCsvReader does (design, Decision 9), in one
// forward pass over the bytes: every byte it acts on is ASCII, and Swift takes `\r\n` as one
// Character and a quote with a combining mark after it as another.
import Foundation

struct CSVRecord: Sendable {
    let line: Int   // where the record starts, from 1
    let fields: [String]
}

struct CSVReader {
    private let bytes: [UInt8]
    private var position = 0
    private var line = 1

    /// The line on which the record of a quoted field that never closes starts, once read.
    private(set) var unterminatedQuoteLine: Int?

    /// Nil when the bytes are not UTF-8 or hold a control character other than tab, line feed,
    /// and carriage return. One leading byte-order mark is skipped.
    init?(_ data: Data) {
        bytes = Array(data)
        guard (try? UTF8Span(validating: bytes.span)) != nil, !Self.holdsRefusedControl(bytes) else { return nil }
        if bytes.starts(with: [0xEF, 0xBB, 0xBF]) { position = 3 }
    }

    /// The next record that is not blank; nil at the end, or when a quoted field never closes.
    /// A record ends at `\r\n`, `\n`, or `\r`, and each of them inside a quoted field becomes
    /// `\n`. A quote inside an unquoted field, and text after a closing quote, are kept as text.
    mutating func next() -> CSVRecord? {
        guard unterminatedQuoteLine == nil else { return nil }
        while position < bytes.count, isBreak(bytes[position]) { skipBreak() }
        guard position < bytes.count else { return nil }

        let start = line
        var fields: [String] = []
        while true {
            var field: [UInt8] = []
            if position < bytes.count, bytes[position] == Self.quote, !readQuoted(into: &field) {
                unterminatedQuoteLine = start
                return nil
            }
            let rest = position
            while position < bytes.count, bytes[position] != Self.comma, !isBreak(bytes[position]) { position += 1 }
            field.append(contentsOf: bytes[rest..<position])
            fields.append(String(decoding: field, as: UTF8.self))

            guard position < bytes.count else { break }
            if isBreak(bytes[position]) {
                skipBreak()
                break
            }
            position += 1
        }
        return CSVRecord(line: start, fields: fields)
    }

    /// Reads from an opening quote past its closing one; false when there is none.
    private mutating func readQuoted(into field: inout [UInt8]) -> Bool {
        position += 1
        while position < bytes.count {
            let byte = bytes[position]
            if isBreak(byte) {
                skipBreak()
                field.append(Self.lineFeed)
                continue
            }
            position += 1
            if byte == Self.quote {
                guard position < bytes.count, bytes[position] == Self.quote else { return true }
                position += 1
            }
            field.append(byte)
        }
        return false
    }

    private mutating func skipBreak() {
        if bytes[position] == Self.carriageReturn, position + 1 < bytes.count, bytes[position + 1] == Self.lineFeed {
            position += 1
        }
        position += 1
        line += 1
    }

    private func isBreak(_ byte: UInt8) -> Bool { byte == Self.lineFeed || byte == Self.carriageReturn }

    /// Whether valid UTF-8 holds a C0 control the reader refuses, DEL, or a C1 control, which is
    /// 0xC2 and a byte up to 0x9F.
    private static func holdsRefusedControl(_ bytes: [UInt8]) -> Bool {
        var previous: UInt8 = 0
        for byte in bytes {
            switch byte {
            case 0x09, lineFeed, carriageReturn: break
            case 0x00...0x1F, 0x7F: return true
            case 0x80...0x9F where previous == 0xC2: return true
            default: break
            }
            previous = byte
        }
        return false
    }

    private static let quote = UInt8(ascii: "\"")
    private static let comma = UInt8(ascii: ",")
    private static let lineFeed = UInt8(ascii: "\n")
    private static let carriageReturn = UInt8(ascii: "\r")
}
