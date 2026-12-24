// The web writer's string escaping (design, Decision 4), checked against the shared golden.
import Foundation
import Testing
@testable import GrimoirePortability

@Suite struct JSONEscapingTests {
    private func escaped(_ text: String) -> String {
        var bytes: [UInt8] = []
        JSONEscaping.append(text, to: &bytes)
        return String(decoding: bytes, as: UTF8.self)
    }

    @Test func theEscapesAreTheWebGoldens() throws {
        // states/escapes.grimoirebackup writes this text as its copy's name and its notes.
        let controls = String(String.UnicodeScalarView((1...0x1F).compactMap { Unicode.Scalar($0) }))
        let text = "Esc" + controls + "\u{7F}\"\\<>&'+`\u{2028}\u{2029}\u{E9}\u{1F600}end"
        let golden = String(decoding: try ContractFixtures.data("collection-backup/v1/states/escapes.grimoirebackup"), as: UTF8.self)
        #expect(golden.contains(#""name":"# + escaped(text) + #","set_code""#))
        #expect(golden.contains(#""notes":"# + escaped(text) + #","inserted_at""#))
    }

    // Utf8JsonWriter's answers for text the golden does not hold, read from .NET 11.0.1.
    @Test(arguments: [
        ("", #""""#), ("\u{0}", #""\u0000""#), ("/", #""/""#), ("\u{80}\u{9F}", #""\u0080\u009F""#),
        ("\u{A0}\u{3000}\u{202F}\u{200A}", #""\u00A0\u3000\u202F\u200A""#), ("\u{200B}\u{AD}\u{180E}", "\"\u{200B}\u{AD}\u{180E}\""),
        ("\u{E000}\u{F8FF}\u{FEFF}", #""\uE000\uF8FF\uFEFF""#),
        ("\u{1680}\u{2000}\u{205F}\u{E001}", #""\u1680\u2000\u205F\uE001""#),
        ("\u{10000}\u{10FFFF}", #""\uD800\uDC00\uDBFF\uDFFF""#), ("e\u{301}\u{FFFD}", "\"e\u{301}\u{FFFD}\""),
    ])
    func theEscapesAreUtf8JsonWriters(_ text: String, _ expected: String) {
        #expect(escaped(text).unicodeScalars.elementsEqual(expected.unicodeScalars))
    }

    @Test func noncharactersAreEscaped() throws {
        // A Swift literal cannot hold U+FFFE or U+FFFF.
        let text = String(String.UnicodeScalarView(try [0xFDD0, 0xFDEF, 0xFFFE, 0xFFFF].map { try #require(Unicode.Scalar(UInt32($0))) }))
        #expect(escaped(text) == #""\uFDD0\uFDEF\uFFFE\uFFFF""#)
    }
}
