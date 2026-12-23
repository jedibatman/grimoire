// JSON strings as the web's writer writes them (design, Decision 4): `Utf8JsonWriter` with
// `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`.

enum JSONEscaping {
    /// Appends `text` as a quoted JSON string. Escaped are the quote, the backslash, controls,
    /// every space but U+0020, line and paragraph separators, private-use and noncharacter code
    /// points, U+FEFF, and, as a surrogate pair, every scalar above U+FFFF. The web also escapes
    /// the code points its .NET version's Unicode data leaves unassigned; here they stay as
    /// they are.
    static func append(_ text: String, to bytes: inout [UInt8]) {
        bytes.append(UInt8(ascii: "\""))
        for scalar in text.unicodeScalars {
            switch scalar.value {
            case 0x22, 0x5C: bytes.append(contentsOf: [UInt8(ascii: "\\"), UInt8(scalar.value)])
            case 0x20...0x7E: bytes.append(UInt8(scalar.value))
            case 0x08: bytes.append(contentsOf: #"\b"#.utf8)
            case 0x09: bytes.append(contentsOf: #"\t"#.utf8)
            case 0x0A: bytes.append(contentsOf: #"\n"#.utf8)
            case 0x0C: bytes.append(contentsOf: #"\f"#.utf8)
            case 0x0D: bytes.append(contentsOf: #"\r"#.utf8)
            case 0x00...0x1F, 0x7F...0xA0, 0x1680, 0x2000...0x200A, 0x2028, 0x2029, 0x202F, 0x205F, 0x3000,
                 0xE000...0xF8FF, 0xFDD0...0xFDEF, 0xFEFF, 0xFFFE...0x10FFFF:
                for unit in scalar.utf16 { appendEscape(unit, to: &bytes) }
            default: bytes.append(contentsOf: scalar.utf8)
            }
        }
        bytes.append(UInt8(ascii: "\""))
    }

    private static func appendEscape(_ unit: UInt16, to bytes: inout [UInt8]) {
        bytes.append(contentsOf: #"\u"#.utf8)
        for shift in [12, 8, 4, 0] {
            let digit = UInt8(unit >> shift & 0xF)
            bytes.append(digit < 10 ? UInt8(ascii: "0") + digit : UInt8(ascii: "A") + digit - 10)
        }
    }
}
