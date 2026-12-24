// The web's text rules on the phone (design, Decision 3). Results are compared scalar by
// scalar: Swift's `==` takes canonically equivalent strings (the Kelvin sign and `K`) as equal.
import Testing
@testable import GrimoirePortability

@Suite struct PortabilityTextTests {
    static let trimmedCodePoints: [UInt32] = [
        0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x20, 0x85, 0xA0, 0x1680, 0x2000, 0x2001, 0x2002, 0x2003, 0x2004, 0x2005, 0x2006,
        0x2007, 0x2008, 0x2009, 0x200A, 0x2028, 0x2029, 0x202F, 0x205F, 0x3000,
    ]

    private func scalars(_ text: String) -> [UInt32] { text.unicodeScalars.map(\.value) }

    // Trim

    @Test func theTrimSetIsTheTwentyFiveCodePoints() {
        #expect(PortabilityText.trimSet.map(\.value).sorted() == Self.trimmedCodePoints)
    }

    @Test(arguments: trimmedCodePoints)
    func trimmingRemovesEachCodePointFromBothEndsOnly(_ value: UInt32) throws {
        let space = String(try #require(Unicode.Scalar(value)))
        #expect(scalars(PortabilityText.trimmed(space + space + "a" + space + "b" + space)) == scalars("a" + space + "b"))
        #expect(PortabilityText.trimmed(space).isEmpty)
    }

    @Test(arguments: ["\u{1C}", "\u{180E}", "\u{200B}", "\u{FEFF}"])
    func trimmingKeepsWhatOnlyOtherRulesTrim(_ kept: String) {
        #expect(scalars(PortabilityText.trimmed(" " + kept + "a" + kept + " ")) == scalars(kept + "a" + kept))
    }

    @Test func trimmingSplitsNoScalarFromItsCombiningMark() {
        // A space and a combining accent are one Character; only the space is trimmed.
        #expect(scalars(PortabilityText.trimmed(" \u{301}a \u{301}")) == [0x301, 0x61, 0x20, 0x301])
        #expect(scalars(PortabilityText.trimmed("a\r\n")) == [0x61])
        #expect(PortabilityText.trimmed("").isEmpty)
    }

    // Presence and length

    @Test func presenceNeedsSomethingBesidesTheTrimSet() throws {
        let blank = String(String.UnicodeScalarView(try Self.trimmedCodePoints.map { try #require(Unicode.Scalar($0)) }))
        #expect(!PortabilityText.isPresent(blank))
        #expect(!PortabilityText.isPresent(""))
        #expect(!PortabilityText.isPresent(nil))
        #expect(PortabilityText.isPresent(blank + "a"))
        #expect(PortabilityText.isPresent("\u{200B}"))
    }

    @Test func aCodePointIsOneScalar() {
        #expect(PortabilityText.codePointCount("") == 0)
        #expect(PortabilityText.codePointCount("\u{1F600}") == 1)
        #expect(PortabilityText.codePointCount("e\u{301}") == 2)
        #expect(PortabilityText.codePointCount("\r\n") == 2)
    }

    // Compares that ignore case

    @Test(arguments: [
        ("SET CODE", "Set code"), ("foil", "FOIL"), ("", ""), ("\u{E9}tude", "\u{C9}TUDE"),
        ("\u{17F}et code", "\u{17F}ET CODE"), ("\u{1E922}", "\u{1E900}"),
    ])
    func matchesIgnoringCase(_ a: String, _ b: String) {
        #expect(PortabilityText.equalsIgnoringCase(a, b))
        #expect(PortabilityText.equalsIgnoringCase(b, a))
    }

    @Test(arguments: [
        ("\u{17F}et code", "Set code"), ("\u{17F}", "s"), ("\u{17F}", "S"), ("\u{212A}", "k"), ("\u{212A}", "K"),
        ("\u{DF}", "SS"), ("\u{DF}", "ss"), ("\u{131}", "I"), ("\u{131}", "i"), ("FO\u{130}L", "foil"),
        ("e\u{301}", "\u{E9}"), ("foil", "foi"), ("foil", "foil "), ("", "a"),
    ])
    func doesNotMatchIgnoringCase(_ a: String, _ b: String) {
        #expect(!PortabilityText.equalsIgnoringCase(a, b))
        #expect(!PortabilityText.equalsIgnoringCase(b, a))
    }

    // Resolution keys

    @Test func theKeysAreTheWebs() throws {
        let vectors = try ContractFixtures.keyVectors()
        #expect(vectors.count == 19)
        for vector in vectors {
            let key = switch vector.rule {
            case .name: PortabilityText.nameKey(vector.input)
            case .setCode: PortabilityText.setCodeKey(vector.input)
            case .collectorNumber: PortabilityText.collectorNumberKey(vector.input)
            }
            #expect(scalars(key) == scalars(vector.key), "\(vector.rule) of \(scalars(vector.input))")
        }
    }

    @Test(arguments: [
        ("a  /  b", "a // b"), ("a // b", "a // b"), ("a / b", "a // b"), ("a\u{3000}/\u{2003}b", "a // b"),
        ("a/b", "a/b"), ("a //b", "a //b"), ("a// b", "a// b"),
        // One or two slashes, then whitespace: the third slash stops every match.
        ("a ///b", "a ///b"), ("a /// b", "a /// b"), ("a / // b", "a // // b"),
        // The match takes the whitespace after it, so the second slash has none before it.
        ("a / / b", "a // / b"), ("a / b / c", "a // b // c"), ("a /", "a /"), ("a / ", "a /"), ("/ b", "/ b"),
        ("a  b / c", "a b // c"), ("a \u{3000} b", "a \u{3000} b"), ("a \t\r\n b", "a b"),
    ])
    func theNameKeyRewritesTheSeparatorThenCollapsesASCIIWhitespace(_ name: String, _ key: String) {
        #expect(scalars(PortabilityText.nameKey(name)) == scalars(key))
    }

    @Test func aLongWhitespaceRunKeysInLinearTime() {
        let run = String(repeating: " ", count: 200_000)
        #expect(PortabilityText.nameKey("a" + run + "b/c") == "a b/c")
    }

    /// Eight MiB, four times a file's limit, so that time growing with the square of the length
    /// is minutes, not the seconds a loaded Mac may take.
    @Test(arguments: ["  /x", " / ", " /"])
    func aLongNameOfSeparatorsIsReadQuickly(_ unit: String) {
        let name = String(repeating: unit, count: 8_388_608 / unit.utf8.count)
        let start = ContinuousClock.now
        let key = PortabilityText.nameKey(name)
        #expect(ContinuousClock.now - start < .seconds(20))
        #expect(key.utf8.count > 1_000_000)
    }

    @Test func theCollectorNumberKeyDropsLeadingNumberSignsAfterTrimming() {
        #expect(PortabilityText.collectorNumberKey(" ##12A# ") == "12a#")
        #expect(PortabilityText.collectorNumberKey("# 12") == " 12")
        #expect(scalars(PortabilityText.collectorNumberKey("#\u{301}1")) == [0x301, 0x31])
        #expect(PortabilityText.collectorNumberKey("##").isEmpty)
    }

    @Test func canonicallyEquivalentTextsAreNotTheSame() {
        #expect(PortabilityText.isSame("\u{E9}", "\u{E9}"))
        #expect(!PortabilityText.isSame("\u{E9}", "e\u{301}"))
        #expect(!PortabilityText.isSame("K", "\u{212A}"))
        #expect(!PortabilityText.isSame("a", "ab"))
        #expect(PortabilityText.isSame(nil, nil))
        #expect(!PortabilityText.isSame(nil, ""))
        #expect(!PortabilityText.isSame("", nil))
    }
}
