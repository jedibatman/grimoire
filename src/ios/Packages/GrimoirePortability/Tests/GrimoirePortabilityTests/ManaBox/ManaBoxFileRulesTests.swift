// The file-level problems, their limits, and their order (design, "ManaBox File-Level Codes On
// The Phone"), and row rules the shared cases do not reach.
import Foundation
import GRDB
import GrimoireData
import Testing
@testable import GrimoirePortability

/// A catalog that records what it is asked.
private struct SpyCatalog: PrintCatalog {
    let facts: [PrintFacts]
    let idReads = Recorder<Set<UUID>>()
    let setReads = Recorder<Set<String>>()

    func prints(ids: Set<UUID>) async throws -> [UUID: PrintFacts] {
        idReads.append(ids)
        return Dictionary(uniqueKeysWithValues: facts.filter { ids.contains($0.id) }.map { ($0.id, $0) })
    }

    func prints(setCodes: Set<String>) async throws -> [PrintFacts] {
        setReads.append(setCodes)
        return facts.filter { print in setCodes.contains { PortabilityText.isSame(TextCase.upper($0), TextCase.upper(print.setCode)) } }
    }

    func basePrints(ids: Set<UUID>) async throws -> [UUID: PrintFacts] { throw FixtureError("not for a preview") }
    func applyingOverlay(to base: [UUID: PrintFacts], in db: Database) throws -> [UUID: PrintFacts] { throw FixtureError("not for a preview") }
}

@Suite struct ManaBoxFileRulesTests {
    private static let header = "Name,Set code,Collector number,Foil,Quantity,Scryfall ID\n"
    private static let boltText = "00000000-0000-4000-8000-000000000001"
    private static let row = "Bolt,STA,42,,1,\(boltText)\n"

    private static func print(
        _ number: Int = 1, id text: String? = nil, name: String = "Bolt", oracle: String? = nil, faces: [String] = [], set: String = "STA", collector: String = "42",
        finishes: [Finish] = [.nonfoil, .foil]
    ) throws -> PrintFacts {
        let id = try #require(UUID(uuidString: text ?? BackupText.id(number)))
        return PrintFacts(
            id: id, oracleID: id, name: name, oracleName: oracle ?? name, faceNames: faces, setCode: set, collectorNumber: collector,
            finishes: finishes)
    }

    private func preview(_ data: Data, _ prints: [PrintFacts]? = nil) async throws -> ManaBoxPreview {
        try await ManaBoxImporter.preview(data, catalog: SpyCatalog(facts: try prints ?? [Self.print()]))
    }

    private func preview(_ text: String, _ prints: [PrintFacts]? = nil) async throws -> ManaBoxPreview {
        try await preview(Data(text.utf8), prints)
    }

    /// The preview's only issue, a file-level one with nothing read.
    private func refusal(_ data: Data) async throws -> ManaBoxIssue {
        let catalog = SpyCatalog(facts: [])
        let preview = try await ManaBoxImporter.preview(data, catalog: catalog)
        #expect(!preview.complete)
        #expect(preview.rows.isEmpty)
        #expect(preview.totals == ManaBoxTotals(rowsRead: 0, importableRows: 0, skippedRows: 0, copiesToAdd: 0, groups: 0))
        #expect(catalog.idReads.values.isEmpty && catalog.setReads.values.isEmpty)
        let issue = try #require(preview.issues.first)
        #expect(preview.issues.count == 1)
        #expect(issue.line == nil && issue.severity == .error)
        #expect(issue.message == ManaBoxImporter.messages[issue.code])
        return issue
    }

    private func refusal(_ text: String) async throws -> ManaBoxIssue { try await refusal(Data(text.utf8)) }

    private func code(_ data: Data) async throws -> String { try await refusal(data).code }
    private func code(_ text: String) async throws -> String { try await refusal(text).code }

    // Limits

    @Test func aFileOfTheMaximumSizeIsRead() async throws {
        #expect(ManaBoxLimits.maxFileBytes == 2_097_152)
        let largest = try ManaBoxContract.generate("file-too-large")
        #expect(largest.count == 2_097_153)
        // One space of the padding less.
        let padding = try #require(largest.firstRange(of: Data("  ".utf8)))
        var fitting = largest
        fitting.remove(at: padding.lowerBound)
        #expect(fitting.count == 2_097_152)
        let preview = try await ManaBoxImporter.preview(fitting, catalog: FixturePrintCatalog(folder: ManaBoxContract.folder))
        #expect(preview.issues.isEmpty)
        #expect(preview.complete)
        #expect(try await code(largest) == "file_too_large")
    }

    @Test func aFileOfTheMostRowsIsRead() async throws {
        #expect(ManaBoxLimits.maxRows == 10_000)
        let preview = try await preview(Self.header + String(repeating: Self.row, count: 10_000))
        #expect(preview.issues.isEmpty)
        #expect(preview.rows.count == 10_000)
        #expect(preview.rows.last?.line == 10_001)
        #expect(try await code(Self.header + String(repeating: Self.row, count: 10_001)) == "too_many_rows")
    }

    /// Blank records are not rows.
    @Test func blankRecordsDoNotCountAsRows() async throws {
        let preview = try await preview(Self.header + String(repeating: "\n" + Self.row, count: 10_000))
        #expect(preview.rows.count == 10_000)
        #expect(preview.issues.isEmpty)
    }

    @Test func theMostCopiesAreImported() async throws {
        #expect(ManaBoxLimits.maxCopies == 25_000)
        #expect(ManaBoxLimits.maxQuantity == 5_000)
        let five = String(repeating: "Bolt,STA,42,,5000,\(Self.boltText)\n", count: 5)
        let full = try await preview(Self.header + five + "Bolt,STA,42,,0,\n")
        #expect(full.complete)
        #expect(full.totals == ManaBoxTotals(rowsRead: 6, importableRows: 5, skippedRows: 1, copiesToAdd: 25_000, groups: 1))

        // The rows and their own issues stay, after the file's.
        let over = try await preview(Self.header + five + "Bolt,STA,42,,0,\n" + Self.row)
        #expect(!over.complete)
        #expect(over.issues.map(\.code) == ["import_too_large", "invalid_quantity"])
        #expect(over.issues.map(\.line) == [nil, 7])
        #expect(over.totals.copiesToAdd == 25_001)
    }

    // The order of the problems

    @Test func theFirstProblemInOrderIsReported() async throws {
        let bad = Data([0xFF])
        let quote = "\"never closed"
        let many = String(repeating: "x\n", count: 10_001)
        #expect(try await code(Data(repeating: 0xFF, count: 2_097_153)) == "file_too_large")
        #expect(try await code(Data(quote.utf8) + bad) == "invalid_encoding")
        #expect(try await code(quote + "\u{1}") == "invalid_encoding")
        #expect(try await code("Name,Other\n" + quote) == "malformed_csv")
        #expect(try await code(quote) == "malformed_csv")
        #expect(try await code(Self.header + many + quote) == "malformed_csv")
        #expect(try await code("Name,Other\n" + many) == "unsupported_csv_header")
        #expect(try await code("Name,Other") == "unsupported_csv_header")
        #expect(try await code(Self.header + many) == "too_many_rows")
        for empty in ["", "\n\r\n\r", "\u{FEFF}", "\u{FEFF}\n", Self.header, Self.header + "\n\n"] {
            #expect(try await code(empty) == "empty_import", "\(empty.debugDescription)")
        }
    }

    @Test func rowsWithoutAnImportableOneAreKept() async throws {
        let preview = try await preview(Self.header + "Bolt,STA,42,,0,\nBolt,XXX,42,,1,\n")
        #expect(!preview.complete)
        #expect(preview.issues.map(\.code) == ["no_importable_rows", "invalid_quantity", "print_not_found"])
        #expect(preview.totals == ManaBoxTotals(rowsRead: 2, importableRows: 0, skippedRows: 2, copiesToAdd: 0, groups: 0))
    }

    // The header

    @Test func anUnsupportedHeaderNamesItsColumns() async throws {
        let issue = try await refusal("Name,Name,Set code,Collector number,Quantity,Foil\n" + Self.row)
        #expect(issue.code == "unsupported_csv_header")
        #expect(issue.details == ["missing": "Scryfall ID", "duplicated": "Name"])
        // Both lists are in the columns' own order, each name once.
        #expect(try await refusal("foil,FOIL,Foil,name, Name ").details
            == ["missing": "Set code, Collector number, Quantity, Scryfall ID", "duplicated": "Name, Foil"])
        #expect(try await refusal("x").details
            == ["missing": "Name, Set code, Collector number, Quantity, Foil, Scryfall ID", "duplicated": ""])
    }

    @Test func aHeaderMatchesInAnyOrderAndCaseWithSpacesAround() async throws {
        let preview = try await preview("\u{3000}SCRYFALL id\t,\"\nquantity \",foil,x,COLLECTOR NUMBER,\u{A0}sEt CoDe,name\n\(Self.boltText),2,foil,,1,2,3\n")
        #expect(preview.complete)
        #expect(preview.rows.map(\.line) == [3])
        #expect(preview.rows.first?.copies == 2)
        // An inner space is part of the name, and `ſ` is no `S`.
        #expect(try await refusal(Self.header.replacing("Set code", with: "Set  code")).details["missing"] == "Set code")
        #expect(try await refusal(Self.header.replacing("Scryfall ID", with: "\u{17F}cryfall ID")).details["missing"] == "Scryfall ID")
    }

    // Quantity

    @Test(arguments: [
        ("1", 1), ("5000", 5_000), ("5001", nil), ("0", nil), ("000", nil), ("0005000", 5_000), (" 7\t", 7), ("\u{2003}7\u{A0}", 7),
        (String(repeating: "0", count: 100) + "7", 7), ("99999999999999999999999999", nil), ("18446744073709551617", nil),
        ("4294967297", nil), ("+1", nil), ("-1", nil), ("1.0", nil), ("1,000", nil), ("1 0", nil), ("1e3", nil), ("0x1", nil), ("", nil),
        (" ", nil), ("１", nil), ("١", nil), ("1\u{301}", nil), ("²", nil), ("\u{200B}1", nil),
    ] as [(String, Int?)])
    func aQuantityIsASCIIDigitsUpTo5000(_ text: String, _ copies: Int?) async throws {
        let preview = try await preview(Self.header + "Bolt,STA,42,,\"\(text)\",\(Self.boltText)\n")
        #expect(preview.rows.first?.copies == copies)
        #expect(preview.issues.map(\.code) == (copies == nil ? ["no_importable_rows", "invalid_quantity"] : []))
    }

    // Rows

    @Test func onlyTheFirstErrorOfARowIsReported() async throws {
        let optional = Self.header.replacing("\n", with: ",Condition,Language,Signed\n")
        let preview = try await preview(optional + """
            Bolt,STA,42,shiny,0,,odd,de,true
            Bolt,STA,42,shiny,1,,odd,de,true
            Bolt,STA,42,,1,,odd,de,true
            Bolt,XXX,42,,1,,,de,true
            Bolt,STA,42,etched,1,,,de,true
            Bolt,STA,42,,1,,de,true

            """)
        #expect(preview.issues.map(\.code)
            == ["no_importable_rows", "invalid_quantity", "invalid_finish", "invalid_condition", "print_not_found", "finish_unavailable", "malformed_row"])
        // Each row still shows what its own values mapped to.
        #expect(preview.rows.map(\.finish) == [nil, nil, .nonfoil, .nonfoil, .etched, nil])
        #expect(preview.rows.map(\.copies) == [nil, 1, 1, 1, 1, nil])
        #expect(preview.rows.map(\.condition) == [nil, nil, nil, .nearMint, .nearMint, nil])
        #expect(preview.rows.allSatisfy { $0.sourceName == "Bolt" })
    }

    @Test func aRowsWarningsComeInOrder() async throws {
        let optional = Self.header.replacing("\n", with: ",Proxy,Signed,Altered,Misprint,Language\n")
        let preview = try await preview(optional + "Bolt,sta,#42,,1,77777777-7777-4777-8777-777777777777,TRUE, true ,yes,True, Ja \n")
        #expect(preview.complete)
        #expect(preview.issues.map(\.code) == ["scryfall_id_not_in_catalog", "language_not_recorded", "attribute_not_recorded"])
        #expect(preview.issues.map(\.details) == [[:], ["language": "Ja"], ["attributes": "Misprint, Signed, Proxy"]])
        #expect(preview.issues.allSatisfy { $0.severity == .warning && $0.line == 2 })
    }

    @Test func aRowWithTooFewFieldsShowsTheNameItHas() async throws {
        let preview = try await preview("Set code,Collector number,Foil,Quantity,Scryfall ID,Name\nSTA,42\nSTA,42,,1,,Bolt,\n")
        #expect(preview.rows.map(\.sourceName) == ["", "Bolt"])
        #expect(preview.issues.map(\.code) == ["no_importable_rows", "malformed_row", "malformed_row"])
    }

    /// As the web's rule: a print that advertises no finish takes any of the three.
    @Test func aPrintWithNoFinishTakesAny() async throws {
        let row = "Bolt,STA,42,etched,1,\(Self.boltText)\n"
        #expect(try await preview(Self.header + row, [Self.print(finishes: [])]).complete)
        #expect(try await preview(Self.header + row, [Self.print(finishes: [.nonfoil, .foil])]).issues.map(\.code)
            == ["no_importable_rows", "finish_unavailable"])
    }

    // Resolution

    @Test func aRowResolvesByIDBeforeItsSetAndNumber() async throws {
        let otherID = "00000000-0000-4000-8000-000000abcdef"
        let other = try Self.print(id: otherID, name: "Other", set: "ABC", collector: "7")
        func resolved(_ name: String, _ id: String) async throws -> (UUID?, [String]) {
            let preview = try await preview(Self.header + "\"\(name)\",STA,42,,1,\"\(id)\"\n", [Self.print(), other])
            return (preview.rows.first?.print?.id, preview.issues.map(\.code))
        }
        let bolt = try Self.print().id
        // The id needs no matching name; it is trimmed, in either case.
        #expect(try await resolved("Any", " \(otherID) ") == (other.id, []))
        #expect(try await resolved("Any", otherID.replacing("abcdef", with: "ABcDEF")) == (other.id, []))
        #expect(try await resolved("Bolt", "") == (bolt, []))
        #expect(try await resolved("Bolt", " ") == (bolt, []))
        for unknown in [BackupText.id(3), "not an id", "{\(otherID)}", otherID.replacing("-", with: "")] {
            #expect(try await resolved("Bolt", unknown) == (bolt, ["scryfall_id_not_in_catalog"]))
        }
        #expect(try await resolved("Other", "") == (nil, ["no_importable_rows", "print_name_mismatch"]))
    }

    /// The name check takes the card's Oracle name and face names, not the print's own name.
    @Test func aPrintsOwnNameIsNotItsCards() async throws {
        let print = try Self.print(name: "Godzilla", oracle: "Bolt // Zap", faces: ["Bolt", "Zap"])
        func codes(_ name: String) async throws -> [String] {
            try await preview(Self.header + "\(name),STA,42,,1,\n", [print]).issues.map(\.code)
        }
        #expect(try await codes("Godzilla") == ["no_importable_rows", "print_name_mismatch"])
        #expect(try await codes("Bolt // Zap") == [])
        #expect(try await codes("zap") == [])
    }

    @Test func aRowShowsItsNameAsWritten() async throws {
        let preview = try await preview(Self.header + " Bolt ,STA,42,,1,\n\"\u{3000}bolt\t\",STA,42,,0,\n")
        #expect(preview.rows.map(\.status) == [.importable, .skipped])
        #expect(preview.rows.map(\.sourceName) == [" Bolt ", "\u{3000}bolt\t"])
    }

    /// Swift takes canonically equivalent texts as equal, the Kelvin sign and `K` among them;
    /// the web compares code points.
    @Test func keysCompareByCodePoint() async throws {
        let prints = [
            try Self.print(1, name: "\u{E9}clair", set: "KHM", collector: "\u{E9}"),
            try Self.print(2, name: "Bolt", set: "KHM", collector: "e\u{301}"),
        ]
        let rows = """
            Bolt,\u{212A}HM,e\u{301},,1,
            Bolt,KHM,e\u{301},,1,
            Bolt,\u{212A}HM,e\u{301},,1,
            \u{C9}CLAIR,khm,\u{C9},,1,
            E\u{301}CLAIR,khm,\u{E9},,1,

            """
        // Whichever spelling of the set comes first.
        for text in [rows, rows.split(separator: "\n").reversed().joined(separator: "\n")] {
            let preview = try await preview(Self.header + text, prints)
            let found = Dictionary(grouping: preview.rows, by: { $0.print?.id }).mapValues(\.count)
            #expect(found == [prints[0].id: 1, prints[1].id: 1, nil: 3])
            #expect(preview.issues.filter { $0.code == "print_name_mismatch" }.count == 1)
            #expect(preview.issues.filter { $0.code == "print_not_found" }.count == 2)
        }
    }

    @Test func aBlankSetCodeOrNumberMatchesNothing() async throws {
        let prints = [try Self.print(set: "", collector: "42"), try Self.print(2, collector: "")]
        let preview = try await preview(Self.header + "Bolt, ,42,,1,\nBolt,STA,\u{2003},,1,\nBolt,STA,#,,1,\n", prints)
        #expect(preview.rows.map(\.status) == [.skipped, .skipped, .importable])
    }

    @Test func theCatalogIsReadInSetsAndNotOncePerRow() async throws {
        let catalog = SpyCatalog(facts: [try Self.print(), try Self.print(2, set: "ABC", collector: "7")])
        let rows = Self.row + "Bolt,abc,7,,1,\nBolt,ABC ,7,,1,\(BackupText.id(9))\nBolt,XYZ,7,,0,\(BackupText.id(8))\n"
        let preview = try await ManaBoxImporter.preview(Data((Self.header + String(repeating: rows, count: 100)).utf8), catalog: catalog)
        #expect(preview.totals.importableRows == 300)
        #expect(preview.totals.groups == 2)
        #expect(catalog.idReads.values.map { Set($0.map(CopyID.text)) } == [[BackupText.id(1), BackupText.id(9)]])
        // Not the set of a row its id resolved.
        #expect(catalog.setReads.values == [["ABC"]])
    }

    /// The catalog is asked only for ASCII set codes, so any other matches nothing by number.
    @Test func aSetCodeThatIsNotASCIIIsNotLookedUp() async throws {
        let catalog = SpyCatalog(facts: [try Self.print(), try Self.print(2, set: "\u{C9}")])
        let rows = "Bolt,\u{E9},42,,1,\nBolt,\u{212A}HM,42,,1,\nBolt,\u{E9},42,,1,\(BackupText.id(2))\n"
        func codes(_ text: String) async throws -> [String] {
            try await ManaBoxImporter.preview(Data((Self.header + text).utf8), catalog: catalog).issues.map(\.code)
        }
        #expect(try await codes(rows) == ["print_not_found", "print_not_found"])
        #expect(catalog.setReads.values.isEmpty)
        // A dotless `i` is upper-cased to an ASCII `I`.
        #expect(try await codes("Bolt,sta,42,,1,\nBolt,\u{131}x,42,,1,\n" + rows).count == 3)
        #expect(catalog.setReads.values == [["STA", "IX"]])
    }

    // Time

    /// Swift orders a run of combining marks whenever it hashes or compares a text that is not
    /// ASCII, which takes minutes for 2 MiB of them.
    @Test func aLongRunOfCombiningMarksIsReadQuickly() async throws {
        let columns = ["Name", "Set code", "Collector number", "Foil", "Quantity", "Scryfall ID", "Condition", "Language", "Signed"]
        let header = columns.joined(separator: ",")
        let marks = "A" + String(repeating: "\u{301}\u{316}", count: 524_000)
        var files = [header + "," + marks + "\nx\n"]
        for index in columns.indices {
            var fields = ["Bolt", "STA", "42", "", "1", "", "", "", ""]
            fields[index] = marks
            files.append(header + "\n" + fields.joined(separator: ",") + "\n")
        }
        for (file, label) in zip(files, ["header"] + columns) {
            let data = Data(file.utf8)
            #expect(data.count > 2_096_000 && data.count <= ManaBoxLimits.maxFileBytes)
            let start = ContinuousClock.now
            let preview = try await preview(data)
            #expect(ContinuousClock.now - start < .seconds(20), "\(label)")
            #expect(preview.rows.count == 1, "\(label)")
        }
    }

    // Comparing previews

    @Test func previewsCompareByCodePoint() async throws {
        func read(_ name: String, _ language: String = "e\u{301}") async throws -> ManaBoxPreview {
            try await preview(Self.header.replacing("\n", with: ",Language\n") + "\(name),STA,42,,1,\(Self.boltText),\(language)\n")
        }
        let first = try await read("e\u{301}")
        #expect(try await first == read("e\u{301}"))
        #expect(try await first != read("\u{E9}"))
        #expect(try await first != read("e\u{301}", "\u{E9}"))
    }
}
