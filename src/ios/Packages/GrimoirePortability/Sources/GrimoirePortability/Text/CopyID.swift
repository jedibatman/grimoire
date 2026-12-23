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
