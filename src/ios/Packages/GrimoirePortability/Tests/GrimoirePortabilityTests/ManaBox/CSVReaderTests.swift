// The reader's rules, those of the web's CollectionCsvReader and CollectionImportParser (design,
// Decision 9).
import Foundation
import Testing
@testable import GrimoirePortability

@Suite struct CSVReaderTests {
    /// Every record as its line and fields, and the line of an unterminated quote.
    private struct Reading: Equatable {
        var records: [Record] = []
        var unterminated: Int?

        struct Record: Equatable {
            let line: Int, fields: [[UInt8]]   // UTF-8, so texts compare by code point
            init(_ line: Int, _ fields: [String]) {
                self.line = line
                self.fields = fields.map { Array($0.utf8) }
            }
        }

        init(_ records: [(Int, [String])] = [], unterminated: Int? = nil) {
            self.records = records.map { Record($0.0, $0.1) }
            self.unterminated = unterminated
        }

        init(_ text: String) throws {
            var reader = try #require(CSVReader(Data(text.utf8)))
            while let record = reader.next() { records.append(Record(record.line, record.fields)) }
            unterminated = reader.unterminatedQuoteLine
            #expect(reader.next() == nil)
        }
    }

    private func expect(_ text: String, _ records: [(Int, [String])], unterminated: Int? = nil) throws {
        #expect(try Reading(text) == Reading(records, unterminated: unterminated), "\(text.debugDescription)")
    }

    // Encoding

    @Test func oneByteOrderMarkIsSkipped() throws {
        try expect("\u{FEFF}Name,Foil\nBolt,foil", [(1, ["Name", "Foil"]), (2, ["Bolt", "foil"])])
        try expect("\u{FEFF}\"a,b\",c", [(1, ["a,b", "c"])])
        try expect("\u{FEFF}\u{FEFF}Name", [(1, ["\u{FEFF}Name"])])
        try expect("a\n\u{FEFF}b", [(1, ["a"]), (2, ["\u{FEFF}b"])])
        try expect("\u{FEFF}", [])
    }

    @Test func everyControlButTabAndLineBreaksIsRefused() {
        for value in UInt32(0)...0x2FF {
            let scalar = Unicode.Scalar(value)!
            let isRefused = (value < 0x20 && ![0x9, 0xA, 0xD].contains(value)) || (0x7F...0x9F).contains(value)
            for text in ["a\(scalar)", "\(scalar)", "\"\(scalar)\"", "\u{FEFF}\(scalar)b"] {
                #expect((CSVReader(Data(text.utf8)) == nil) == isRefused, "U+\(String(value, radix: 16))")
            }
        }
    }

    @Test(arguments: [
        [0x80], [0xC2], [0xC0, 0x80], [0x41, 0xE9, 0x2C], [0xED, 0xA0, 0x80], [0xF4, 0x90, 0x80, 0x80], [0xF0, 0x9F, 0x98], [0xFF, 0xFE, 0x41, 0x00],
    ] as [[UInt8]])
    func bytesThatAreNotUTF8AreRefused(_ bytes: [UInt8]) {
        #expect(CSVReader(Data(bytes)) == nil)
    }

    // Fields

    @Test func fieldsAreSplitAtCommas() throws {
        try expect("a,,b, c ,", [(1, ["a", "", "b", " c ", ""])])
        try expect(",", [(1, ["", ""])])
        try expect(" ", [(1, [" "])])
        try expect("é,e\u{301},🃏,\t", [(1, ["é", "e\u{301}", "🃏", "\t"])])
    }

    @Test func quotedFieldsKeepCommasQuotesAndLineBreaks() throws {
        try expect("\"a,b\",\"say \"\"hi\"\"\",\"\"\"\",\"\"", [(1, ["a,b", "say \"hi\"", "\"", ""])])
        try expect("\"\"\"\"\"\"", [(1, ["\"\""])])
        try expect("\"\",x", [(1, ["", "x"])])
        try expect("\",", [], unterminated: 1)
        try expect("\"\u{301}\",x", [(1, ["\u{301}", "x"])])
        try expect("\"a\nb\"\nc", [(1, ["a\nb"]), (3, ["c"])])
    }

    /// The web turns every line break into one line feed before it reads the file.
    @Test func everyLineBreakInAQuotedFieldBecomesOneLineFeed() throws {
        try expect("\"a\r\nb\rc\nd\r\r\ne\n\re\"\r\nf", [(1, ["a\nb\nc\nd\n\ne\n\ne"]), (9, ["f"])])
    }

    /// RFC 4180 leaves these undefined; the web keeps the text as it stands.
    @Test func aQuoteOutOfPlaceIsText() throws {
        try expect(#"a"b,"c"d,"e"f"g", "h""#, [(1, [#"a"b"#, "cd", #"ef"g""#, #" "h""#])])
        try expect("\"a\"b\"c\nd", [(1, ["ab\"c"]), (2, ["d"])])
    }

    // Records

    @Test func aRecordEndsAtAnyLineBreak() throws {
        try expect("a\r\nb\nc\rd", [(1, ["a"]), (2, ["b"]), (3, ["c"]), (4, ["d"])])
        try expect("a,b\n", [(1, ["a", "b"])])
        try expect("a,\n,b", [(1, ["a", ""]), (2, ["", "b"])])
    }

    @Test func blankRecordsAreIgnoredButCounted() throws {
        try expect("\n\r\n\ra\n\n\r\n\rb\n\n", [(4, ["a"]), (8, ["b"])])
        try expect("a\n \n\"\"\nb", [(1, ["a"]), (2, [" "]), (3, [""]), (4, ["b"])])
        try expect("", [])
        try expect("\r\n\n\r", [])
    }

    @Test func anUnterminatedQuoteEndsTheReading() throws {
        try expect("a\n\nb,\"c\nd\n", [(1, ["a"])], unterminated: 3)
        try expect("\"", [], unterminated: 1)
        try expect("\"a\"\"", [], unterminated: 1)
    }
}
