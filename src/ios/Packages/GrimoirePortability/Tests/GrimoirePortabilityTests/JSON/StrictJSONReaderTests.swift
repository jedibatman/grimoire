// The strict reader of backup files (design, Decision 2): the facts Foundation's parsers hide,
// RFC 8259's grammar, and which defects refuse the file and which only spoil one value.
import Foundation
import Testing
@testable import GrimoirePortability

@Suite struct StrictJSONReaderTests {
    // Members and values

    @Test func membersReadInAnyOrder() throws {
        let copy = #"{"name":"Bolt","id":"x"}"#
        for text in [#"{"version":1,"copies":[\#(copy)],"source":"ios"}"#, #"{"copies":[\#(copy)],"source":"ios","version":1}"#] {
            let document = try read(text)
            #expect(shown(document.members?["version"]) == "number 1")
            #expect(shown(document.members?["source"]) == "text ios")
            #expect(shown(document.members?["copies"]) == "container")
            #expect(shown(document.members?["absent"]) == nil)
            #expect(document.copyCount == 1)
            let members = try #require(document.copies?.first?.members)
            #expect(shown(members["name"]) == "text Bolt")
            #expect(shown(members["id"]) == "text x")
        }
    }

    @Test func everyKindOfValueIsKept() throws {
        let members = try #require(try read(
            #" { "a" : null , "b":true,"c":false,"d":[1,{"x":[]}],"e":{},"f":"","g":-1.5E+3 } "#).members)
        #expect(["a", "b", "c", "d", "e", "f", "g"].map { shown(members[$0]) }
            == ["null", "true", "false", "container", "container", "text ", "number -1.5E+3"])
    }

    @Test func whitespaceMayStandBetweenAnyTokens() throws {
        let space = " \t\r\n"
        let text = ["{", #""copies""#, ":", "[", "{", #""a""#, ":", "1", ",", #""b""#, ":", "[", "]", "}", ",", "2", "]", "}"]
            .joined(separator: space)
        let document = try read(space + text + space)
        #expect(document.copyCount == 2)
        #expect(shown(document.copies?.first?.members?["b"]) == "container")
    }

    @Test(arguments: ["\u{B}", "\u{C}", "\u{A0}", "\u{2028}", "\u{FEFF}", "/**/", "//\n"])
    func nothingElseIsWhitespace(_ text: String) {
        #expect(failure("{\(text)}") == .malformed)
        #expect(failure("{}\(text)") == .malformed)
    }

    @Test func aTopLevelValueThatIsNotAnObjectHasNoMembers() throws {
        for text in ["[]", "1", "null", #""format""#, #"[{"copies":[{}]}]"#] {
            let document = try read(text)
            #expect(document.members == nil)
            #expect(document.copies == nil)
            #expect(document.copyCount == 0)
        }
    }

    // Copies

    @Test func onlyATopLevelArrayNamedCopiesHoldsCopies() throws {
        for text in [#"{"copies":{}}"#, #"{"copies":"x"}"#, #"{"copies":null}"#, #"{"x":{"copies":[{}]}}"#, #"{"Copies":[{}]}"#, "{}"] {
            let document = try read(text)
            #expect(document.copies == nil)
            #expect(document.copyCount == 0)
        }
        #expect(try read(#"{"copies":[]}"#).copies?.count == 0)
        #expect(try read(#"{"\u0063opies":[{}]}"#).copyCount == 1)
    }

    @Test func anElementThatIsNotAnObjectIsNotACopy() throws {
        let document = try read(#"{"copies":[1,[{"a":1}],"x",null,{"copies":[{},{}],"a":2},{}]}"#)
        #expect(document.copyCount == 6)
        #expect(document.copies?.map { $0.members == nil } == [true, true, true, true, false, false])
        let copy = document.copies?[4].members
        #expect(shown(copy?["a"]) == "number 2")
        #expect(shown(copy?["copies"]) == "container")
    }

    @Test func copiesPastTheLimitAreCheckedAndCountedButNotKept() throws {
        let document = try read(#"{"copies":[{"a":1},{"a":"x"},{"a":3},4]}"#, keepingCopies: 2)
        #expect(document.copyCount == 4)
        #expect(document.copies?.count == 2)
        #expect(shown(document.copies?.first?.members?["a"]) == "number 1")
        #expect(shown(document.copies?.last?.members?["a"]) == "text x")
        #expect(failure(#"{"copies":[{"a":1},2,{"a":3,"a":3}]}"#, keepingCopies: 2) == .malformed)
    }

    // Duplicate names

    @Test(arguments: [
        #"{"name":1,"name":1}"#, #"{"name":1,"\u006eame":1}"#, #"{"copies":[],"copies":[]}"#,
        #"{"copies":[{"name":1,"x":2,"name":1}]}"#, #"{"copies":[{"name":1,"\u006eame":1}]}"#,
        #"{"copies":[{"x":[{"a":1,"a":1}]}]}"#, #"{"x":{"y":{"a":1,"a":1}}}"#, #"{"":1,"":1}"#,
        #"{"\ud83d\ude00":1,"😀":1}"#, #"{"\u0000":1,"\u0000":1}"#, #"[{"a":1,"a":1}]"#,
    ])
    func aRepeatedMemberNameIsMalformed(_ text: String) {
        #expect(failure(text) == .malformed)
    }

    @Test func namesAreComparedScalarByScalar() throws {
        // The last pair and the Kelvin sign are equal under Swift's `==`.
        let members = try #require(try read(
            #"{"name":1,"Name":2,"name ":3,"K":4,"\u212a":5,"\u00e9":6,"e\u0301":7,"a":{"name":1}}"#).members)
        #expect(["name", "Name", "name ", "K", "\u{212A}", "\u{E9}", "e\u{301}"].map { shown(members[$0]) }
            == (1...7).map { "number \($0)" })
        #expect(try read(#"{"copies":[{"a":1},{"a":1}]}"#).copyCount == 2)
    }

    // Depth

    @Test func depth64IsAcceptedAnd65IsMalformed() throws {
        func nested(_ depth: Int, _ open: String, _ close: String) -> String {
            String(repeating: open, count: depth) + String(repeating: close, count: depth)
        }
        // The top-level object is depth 1, `copies` 2, and a copy 3.
        #expect(try read(#"{"x":"# + nested(63, "[", "]") + "}").members != nil)
        #expect(failure(#"{"x":"# + nested(64, "[", "]") + "}") == .malformed)
        #expect(try read(#"{"copies":[{"x":"# + nested(61, "[", "]") + "}]}").copyCount == 1)
        #expect(failure(#"{"copies":[{"x":"# + nested(62, "[", "]") + "}]}") == .malformed)
        #expect(try read(nested(64, "[", "]")).members == nil)
        #expect(failure(nested(65, "[", "]")) == .malformed)
        let objects = String(repeating: #"{"x":"#, count: 63) + "{}" + String(repeating: "}", count: 63)
        #expect(try read(objects).members != nil)
        #expect(failure(#"{"x":"# + objects + "}") == .malformed)
        // Depth counts open containers, not all of them.
        #expect(try read("[" + Array(repeating: "[[]]", count: 100).joined(separator: ",") + "]").members == nil)
    }

    @Test func aHostileDepthIsMalformedWithoutACrash() {
        #expect(failure(String(repeating: "[", count: 100_000)) == .malformed)
        #expect(failure(String(repeating: #"{"a":"#, count: 100_000)) == .malformed)
        #expect(failure(#"{"copies":[{"x":"# + String(repeating: "[", count: 100_000) + String(repeating: "]", count: 100_000) + "}]}") == .malformed)
    }

    // Grammar

    @Test(arguments: [
        "", " ", "{} {}", "{}1", "1 2", "{}]", "{},", "{", "}", "[", "]", "[1,]", "[,1]", "[1 2]", "[1,,2]", #"{"a"}"#, #"{"a":}"#,
        #"{"a":1,}"#, #"{,"a":1}"#, #"{"a":1 "b":2}"#, #"{"a" 1}"#, #"{a:1}"#, "{1:1}", "{null:1}", "{'a':1}", "[}", #"{"a":1]"#,
        "tru", "True", "nul", "nulll", "truefalse", "NaN", "Infinity", "undefined",
        "01", "-01", "-", "+1", ".5", "1.", "1.e1", "1e", "1e+", "0x1", "1_0", "--1", "1.0.0", "\u{FF11}",
        "\"", #""a"#, #""\"#, #""\""#, #""\x""#, #""\u""#, #""\u12""#, #""\u12G4""#, #""\u 123""#, #""\U0041""#, #""\'""#, #""\ud83d\x""#,
        "\"\n\"", "\"\t\"", "\"\u{0}\"", "\"\u{1F}\"", "{\"a\u{1}\":1}", "{\"a\":\"b\u{A}\"}",
    ])
    func whatTheGrammarDoesNotAllowIsMalformed(_ text: String) {
        #expect(failure(text) == .malformed)
        #expect(failure(#"{"copies":[{"x":"# + text + "}]}") == .malformed)
    }

    @Test(arguments: ["1", "1.0", "1e1", "-0", "0", "0.10", "1E-07", "-12.5e+3", "99999999999999999999"])
    func numbersKeepTheirText(_ token: String) throws {
        #expect(shown(try read(#"{"version":\#(token)}"#).members?["version"]) == "number " + token)
        #expect(shown(try read(#"{"copies":[{"n": \#(token) }]}"#).copies?.first?.members?["n"]) == "number " + token)
    }

    // Strings

    @Test func stringsAreUnescaped() throws {
        let text = #"{"a":"\"\\\/\b\f\n\r\t\u0041\u00e9\u00E9\uD83D\uDE00é😀\u007f\uFFFF","b":"plain é"}"#
        let members = try #require(try read(text).members)
        #expect(shown(members["a"]) == "text \"\\/\u{8}\u{C}\n\r\tA\u{E9}\u{E9}\u{1F600}\u{E9}\u{1F600}\u{7F}"
            + String(try #require(Unicode.Scalar(0xFFFF as UInt32))))
        #expect(shown(members["b"]) == "text plain \u{E9}")
    }

    @Test(arguments: [
        #"\u0000"#, #"a\u0000b"#, #"\ud83d"#, #"\uDE00"#, #"\ud83dx"#, #"\ud83d\n"#, #"\ud83d\u0041"#, #"\ude00\ud83d"#,
        #"\ud83d\ud83d\ude00"#, #"\ud83d😀"#,
    ])
    func aNullOrAnUnpairedSurrogateSpoilsOnlyItsValue(_ escaped: String) throws {
        let document = try read(#"{"top":"\#(escaped)","copies":[{"name":"\#(escaped)","notes":"ok","deep":["\#(escaped)"]},"\#(escaped)"]}"#)
        #expect(shown(document.members?["top"]) == "invalid text")
        #expect(shown(document.copies?.first?.members?["name"]) == "invalid text")
        #expect(shown(document.copies?.first?.members?["notes"]) == "text ok")
        #expect(document.copyCount == 2)
    }

    @Test(arguments: [#"\ud83d"#, #"\ude00"#, #"a\ud83db"#, #"\ud83d\ud83d\ude00"#])
    func anUnpairedSurrogateInANameIsMalformed(_ escaped: String) {
        #expect(failure(#"{"\#(escaped)":1}"#) == .malformed)
        #expect(failure(#"{"copies":[{"\#(escaped)":1}]}"#) == .malformed)
        #expect(failure(#"{"copies":[{"x":[{"\#(escaped)":1}]}]}"#) == .malformed)
        #expect(failure(#"{"x":{"y":{"\#(escaped)":1}}}"#) == .malformed)
    }

    @Test func aNullEscapeInANameIsAName() throws {
        #expect(shown(try read(#"{"a\u0000":1,"a":2}"#).members?["a\u{0}"]) == "number 1")
    }

    // Encoding

    @Test func oneByteOrderMarkIsSkipped() throws {
        let mark: [UInt8] = [0xEF, 0xBB, 0xBF]
        #expect(try read(mark + Array(#"{"a":1}"#.utf8)).members != nil)
        #expect(failure(mark + mark + Array("{}".utf8)) == .malformed)
        #expect(failure(mark) == .malformed)
        #expect(failure(Array(" ".utf8) + mark + Array("{}".utf8)) == .malformed)
    }

    @Test(arguments: [
        [0xC3, 0x28], [0x80], [0xFF], [0xC0, 0x80], [0xE0, 0x80, 0x80], [0xED, 0xA0, 0x80], [0xF4, 0x90, 0x80, 0x80], [0xE2, 0x82],
        [0xF0, 0x9F, 0x98],
    ] as [[UInt8]])
    func invalidUTF8IsReportedBeforeAnythingElse(_ bytes: [UInt8]) {
        #expect(failure(Array(#"{"a":""#.utf8) + bytes + Array(#""}"#.utf8)) == .invalidEncoding)
        // The text before it is malformed, and the byte-order mark hides nothing.
        #expect(failure(Array("{]".utf8) + bytes) == .invalidEncoding)
        #expect(failure([0xEF, 0xBB, 0xBF] + bytes) == .invalidEncoding)
    }

    @Test func aSliceOfALargerDataIsReadFromItsOwnStart() throws {
        let data = Data(#"xx{"a":1}xx"#.utf8)
        #expect(shown(try StrictJSONReader.read(data[2..<9], keepingCopies: 1).members?["a"]) == "number 1")
    }

    // Damaged input

    static let small = Array(#"{"format":"é\ud83d\ude00😀","v":-1.5e+3,"copies":[{"id":"a\n","x":[true,null,{"y":false}]},[1]]}"#.utf8)

    @Test func everyTruncationFailsWithoutACrash() throws {
        #expect(try read(Self.small).copyCount == 2)
        for length in 0..<Self.small.count {
            #expect(failure(Array(Self.small[..<length])) != nil, "cut at \(length)")
        }
    }

    @Test func everyDamagedByteIsReadWithoutACrash() {
        for index in Self.small.indices {
            for byte in [0x00, 0x22, 0x2C, 0x30, 0x5B, 0x5C, 0x5D, 0x75, 0x7B, 0x7D, 0x80, 0xFF] as [UInt8] {
                var bytes = Self.small
                bytes[index] = byte
                _ = try? read(bytes)
            }
        }
    }

    @Test func theSharedMalformedFilesAreMalformed() throws {
        let folder = ContractFixtures.root.appending(path: "collection-backup/v1/invalid")
        let names = try FileManager.default.contentsOfDirectory(atPath: folder.path())
        for name in names where name.hasPrefix("malformed-") || name == "surrogate-member-name.grimoirebackup" {
            #expect(failure(Array(try ContractFixtures.data("collection-backup/v1/invalid/" + name))) == .malformed, "\(name)")
        }
        #expect(failure(Array(try ContractFixtures.data("collection-backup/v1/invalid/bom-then-invalid-utf8.grimoirebackup"))) == .invalidEncoding)
        #expect(names.contains("malformed-depth-65.grimoirebackup"))
    }

    @Test func theSharedValidFilesAreRead() throws {
        let folder = ContractFixtures.root.appending(path: "collection-backup/v1/valid")
        for name in try FileManager.default.contentsOfDirectory(atPath: folder.path()) {
            let document = try StrictJSONReader.read(try ContractFixtures.data("collection-backup/v1/valid/" + name), keepingCopies: 100)
            #expect(shown(document.members?["format"]) == "text grimoire-collection-backup", "\(name)")
            #expect(document.copies != nil, "\(name)")
        }
    }

    // Size

    @Test func manyMembersReadInLinearTime() throws {
        let names = (0..<100_000).map { #""m\#($0)":0"# }.joined(separator: ",")
        #expect(shown(try read("{\(names)}").members?["m99999"]) == "number 0")
        // A large object's name table must not be cleared again for each small object after it.
        let small = Array(repeating: "{}", count: 100_000).joined(separator: ",")
        #expect(try read(#"{"copies":[{\#(names)},\#(small)]}"#, keepingCopies: 1).copyCount == 100_001)
        #expect(failure("{\(names),\"m0\":0}") == .malformed)
    }

    // Helpers

    private func read(_ text: String, keepingCopies limit: Int = .max) throws -> StrictJSONDocument {
        try StrictJSONReader.read(Data(text.utf8), keepingCopies: limit)
    }

    private func read(_ bytes: [UInt8]) throws -> StrictJSONDocument {
        try StrictJSONReader.read(Data(bytes), keepingCopies: .max)
    }

    private func failure(_ text: String, keepingCopies limit: Int = .max) -> StrictJSONError? {
        failure(Array(text.utf8), keepingCopies: limit)
    }

    private func failure(_ bytes: [UInt8], keepingCopies limit: Int = .max) -> StrictJSONError? {
        do {
            _ = try StrictJSONReader.read(Data(bytes), keepingCopies: limit)
            return nil
        } catch {
            return error
        }
    }

    /// A value as text to compare: its kind, then its scalars as they are.
    private func shown(_ value: JSONMemberValue?) -> String? {
        switch value {
        case nil: nil
        case .null: "null"
        case .bool(let value): "\(value)"
        case .number(let token): "number " + token
        case .text(let text): "text " + text
        case .invalidText: "invalid text"
        case .container: "container"
        }
    }
}
