// The one helper that writes and orders copy ids (design, Decision 2). `UUID.uuidString` is
// upper case; the backup format's ids are lowercase.
import Foundation

public enum CopyID {
    /// The id as 36 characters of lowercase hyphenated text.
    public static func text(_ id: UUID) -> String {
        withUnsafeBytes(of: id.uuid) { bytes in
            String(unsafeUninitializedCapacity: 36) { text in
                var length = 0
                for (index, byte) in bytes.enumerated() {
                    if index == 4 || index == 6 || index == 8 || index == 10 {
                        text[length] = UInt8(ascii: "-")
                        length += 1
                    }
                    text[length] = hexDigit(byte >> 4)
                    text[length + 1] = hexDigit(byte & 0xF)
                    length += 2
                }
                return length
            }
        }
    }

    /// The id that a hyphenated UUID of exactly 36 characters names, in either letter case, with
    /// nothing trimmed; nil for any other text.
    static func parse(_ text: String) -> UUID? {
        guard text.utf8.count == 36 else { return nil }
        for (index, byte) in text.utf8.enumerated() {
            let isHyphen = index == 8 || index == 13 || index == 18 || index == 23
            switch byte {
            case UInt8(ascii: "-") where isHyphen: continue
            case UInt8(ascii: "0")...UInt8(ascii: "9"), UInt8(ascii: "a")...UInt8(ascii: "f"), UInt8(ascii: "A")...UInt8(ascii: "F"):
                if isHyphen { return nil }
            default: return nil
            }
        }
        return UUID(uuidString: text)
    }

    /// The ids in ordinal order of their lowercase text.
    public static func ordered(_ ids: some Sequence<UUID>) -> [UUID] {
        ids.sorted(by: precedes)
    }

    /// Whether `a`'s lowercase text sorts before `b`'s. The hyphens stand at fixed places and
    /// `0` to `9` sort before `a` to `f`, so the texts order as the ids' bytes do.
    static func precedes(_ a: UUID, _ b: UUID) -> Bool {
        withUnsafeBytes(of: a.uuid) { a in
            withUnsafeBytes(of: b.uuid) { b in a.lexicographicallyPrecedes(b) }
        }
    }

    private static func hexDigit(_ value: UInt8) -> UInt8 {
        value < 10 ? UInt8(ascii: "0") + value : UInt8(ascii: "a") + value - 10
    }
}
