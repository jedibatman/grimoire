// Reading a backup (change add-collection-backup-format's design, "Format Version 1", "File-Level
// Issues", and "Row Errors").
import Foundation
import GrimoireData
import Testing
@testable import GrimoirePortability

@Suite struct BackupReaderTests {
    private func read(_ changes: [String: String?] = [:], copies: [String] = [BackupText.copy()]) -> BackupDocument {
        BackupReader.read(BackupText.file(changes, copies: copies))
    }

    private func row(_ changes: [String: String?]) throws -> BackupReadRow {
        let document = read(copies: [BackupText.copy(changes)])
        #expect(document.fileIssue == nil)
        return try #require(document.rows.first)
    }

    private func scalars(_ text: String?) -> [UInt32]? { text.map { $0.unicodeScalars.map(\.value) } }

    // A valid file

    @Test func aValidFileReads() throws {
        let document = read()
        #expect(document.fileIssue == nil)
        #expect(document.fileIssueDetails.isEmpty)
        #expect(document.copiesRead == 1)
        #expect(document.header == BackupHeader(
            version: 1, exportedAt: "2026-12-08T12:00:00Z", source: "web", account: nil, copyCount: 1))
        let id = try #require(UUID(uuidString: BackupText.id))
        let time = Date(timeIntervalSince1970: 1_780_308_000)
        #expect(document.rows == [BackupReadRow(
            index: 0, copyID: id,
            copy: Copy(
                id: id, name: "Lightning Bolt", setCode: "STA", collectorNumber: "105",
                catalogPrintID: UUID(uuidString: "b14fae63-2e82-49c1-8e62-d84a65f27479"), finish: .foil, condition: .nearMint, notes: nil,
                insertedAt: time, updatedAt: time),
            error: nil)])
    }

    // File-level issues

    /// Each defect alone gives its issue, and with every later one too it is still the only one given.
    @Test func onlyTheFirstFileIssueIsReported() throws {
        let twice = [BackupText.copy(), BackupText.copy()]
        let defects: [(issue: BackupFileIssue, changes: [String: String?])] = [
            (.unsupportedFormat, ["format": #""other""#]),
            (.newerVersion, ["version": "2"]),
            (.invalidDocument, ["exported_at": #""yesterday""#]),
        ]
        for (index, defect) in defects.enumerated() {
            #expect(read(defect.changes).fileIssue == defect.issue)
            let later = defects[index...].reduce(into: [String: String?]()) { $0.merge($1.changes) { first, _ in first } }
            let document = read(later, copies: twice)
            #expect(document.fileIssue == defect.issue)
            #expect(document.header == nil)
            #expect(document.rows.isEmpty)
            #expect(document.fileIssueDetails.isEmpty)
        }
        #expect(read(["version": "1.0", "exported_at": "1"], copies: twice).fileIssue == .unsupportedVersion)

        // Broken JSON hides every member, invalid UTF-8 hides the JSON, and the size hides both.
        var bytes = BackupText.file(["format": #""other""#]) + Data("x".utf8)
        #expect(BackupReader.read(bytes).fileIssue == .malformedJSON)
        bytes.append(0xFF)
        #expect(BackupReader.read(bytes).fileIssue == .invalidEncoding)
        bytes.append(Data(repeating: 0x20, count: BackupFormat.maxFileBytes + 1 - bytes.count))
        #expect(BackupReader.read(bytes).fileIssue == .fileTooLarge)
        // One byte less is a file of the largest size, which is read.
        #expect(BackupReader.read(bytes.dropLast()).fileIssue == .invalidEncoding)
    }

    @Test(arguments: ["null", "1", "[]", #""grimoire-collection-backup ""#, #""Grimoire-collection-backup""#, #""grimoire-collection-backup\u0000""#])
    func anotherFormatIsUnsupported(_ format: String) {
        #expect(read(["format": format]).fileIssue == .unsupportedFormat)
    }

    @Test func aFileWithoutAFormatOrAnObjectIsUnsupported() {
        #expect(read(["format": nil]).fileIssue == .unsupportedFormat)
        for text in ["[]", "1", "null", #""grimoire-collection-backup""#] {
            #expect(BackupReader.read(Data(text.utf8)).fileIssue == .unsupportedFormat)
        }
    }

    @Test(arguments: [
        ("1", nil), ("2", .newerVersion), ("10", .newerVersion), ("99999999999999999999", .newerVersion),
        ("0", .unsupportedVersion), ("-0", .unsupportedVersion), ("-1", .unsupportedVersion), ("-99999999999999999999", .unsupportedVersion),
        ("1.0", .unsupportedVersion), ("2.0", .unsupportedVersion), ("1e0", .unsupportedVersion), ("1e1", .unsupportedVersion),
        ("2E5", .unsupportedVersion), (#""1""#, .unsupportedVersion), ("true", .unsupportedVersion), ("null", .unsupportedVersion),
        ("[1]", .unsupportedVersion), (nil, .unsupportedVersion),
    ] as [(String?, BackupFileIssue?)])
    func theVersionIsReadFromItsText(_ version: String?, _ issue: BackupFileIssue?) {
        #expect(read(["version": version]).fileIssue == issue)
    }

    @Test(arguments: [
        ("source", #""Web""#), ("source", #""""#), ("source", #"" web""#), ("source", #""web_1""#), ("source", #""wéb""#),
        ("source", #""abcdefghijklmnopqrstuvwxyz1234567""#), ("source", "1"), ("source", "null"), ("source", nil),
        ("exported_at", #""2026-12-08T12:00:00""#), ("exported_at", #""2025-02-29T12:00:00Z""#), ("exported_at", "1"),
        ("exported_at", "null"), ("exported_at", nil),
        ("copies", "{}"), ("copies", "null"), ("copies", #""x""#), ("copies", nil),
        ("account", #""34c20e5a""#), ("account", #"" 34c20e5a-40f3-57e0-a0e4-35661196b308 ""#),
        ("account", #""34c20e5a-40f3-57e0-a0e4-35661196b30g""#), ("account", #""34c20e5a40f357e0a0e435661196b308""#),
        ("account", #""{34c20e5a-40f3-57e0-a0e4-35661196b308}""#), ("account", #""34c20e5a-40f3-57e0-a0e4-35661196b3\u0000""#),
        ("account", #""00000000-0000-0000-0000-000000000000""#), ("account", #""""#), ("account", "1"), ("account", "false"),
        ("account", "{}"),
    ] as [(String, String?)])
    func anInvalidHeaderMemberDamagesTheFile(_ member: String, _ value: String?) {
        let document = read([member: value])
        #expect(document.fileIssue == .invalidDocument)
        #expect(document.header == nil)
    }

    @Test(arguments: ["web", "ios", "other-app", "a", "-", "abcdefghijklmnopqrstuvwxyz123456"])
    func anySourceTokenIsKeptAsRead(_ source: String) {
        #expect(read(["source": #""\#(source)""#]).header?.source == source)
    }

    @Test(arguments: [
        (nil, nil), ("null", nil),
        (#""34c20e5a-40f3-57e0-a0e4-35661196b308""#, "34c20e5a-40f3-57e0-a0e4-35661196b308"),
        (#""34C20E5A-40F3-57E0-A0E4-35661196B308""#, "34c20e5a-40f3-57e0-a0e4-35661196b308"),
    ] as [(String?, String?)])
    func theAccountIsAMarkerOrNone(_ account: String?, _ marker: String?) {
        let document = read(["account": account])
        #expect(document.fileIssue == nil)
        #expect(document.header != nil)
        #expect(document.header?.account.map(CopyID.text) == marker)
    }

    // Counts and shared ids

    @Test func copiesReadIsTheLengthOfCopiesOnceTheFormatIsRight() {
        let two = [BackupText.copy(), "1"]
        #expect(read(copies: two).copiesRead == 2)
        #expect(read(["version": "2"], copies: two).copiesRead == 2)
        #expect(read(["version": #""1""#], copies: two).copiesRead == 2)
        #expect(read(["exported_at": "1"], copies: two).copiesRead == 2)
        #expect(read(["account": "1"], copies: two).copiesRead == 2)
        #expect(read(copies: [BackupText.copy(), BackupText.copy()]).copiesRead == 2)
        #expect(read(["format": "1"], copies: two).copiesRead == 0)
        #expect(read(["copies": "{}"]).copiesRead == 0)
        #expect(read(["copies": nil]).copiesRead == 0)
        #expect(BackupReader.read(BackupText.file(copies: two) + Data("x".utf8)).copiesRead == 0)
    }

    @Test func theCopyLimitComesBeforeSharedIDsAndAfterMalformedJSON() {
        let filler = [BackupText.copy()] + [String](repeating: "{}", count: 99_999)
        let full = read(copies: filler)
        #expect(full.fileIssue == nil)
        #expect(full.rows.count == 100_000)

        let marker = "34c20e5a-40f3-57e0-a0e4-35661196b308"
        let repeated = read(["account": #""\#(marker)""#], copies: filler + [BackupText.copy()])
        #expect(repeated.fileIssue == .tooManyCopies)
        #expect(repeated.copiesRead == 100_001)
        #expect(repeated.header?.copyCount == 100_001)
        #expect(repeated.header?.account.map(CopyID.text) == marker)
        #expect(repeated.rows.isEmpty)

        #expect(read(["source": "1"], copies: filler + ["1"]).fileIssue == .invalidDocument)
        #expect(read(copies: filler + [#"{"a":1,"a":2}"#]).fileIssue == .malformedJSON)
    }

    @Test func aSharedIDNamesTheFirstRowInFileOrderThatSharesOne() {
        func copy(_ id: String) -> String { BackupText.copy(["id": #""\#(id)""#]) }
        let b = "0d0d00bb-0000-4000-8000-0000000000bb", a = "0d0d00aa-0000-4000-8000-0000000000aa"
        let document = read(copies: [
            copy(BackupText.id(1)), copy("0D0D00BB-0000-4000-8000-0000000000BB"), copy(a), copy("0D0D00AA-0000-4000-8000-0000000000AA"), copy(b),
        ])
        #expect(document.fileIssue == .duplicateCopyID)
        #expect(document.fileIssueDetails == ["copyId": b])
        #expect(document.header?.copyCount == 5)
        #expect(document.rows.isEmpty)
    }

    @Test func aRowWithAnErrorStillSharesItsID() {
        for defect in [["game": "1"], ["updated_at": "1"]] {
            #expect(read(copies: [BackupText.copy(defect), BackupText.copy()]).fileIssue == .duplicateCopyID)
        }
        // An invalid id is no id, so two of them share nothing.
        #expect(read(copies: [BackupText.copy(["id": "1"]), BackupText.copy(["id": "1"])]).fileIssue == nil)
    }

    // Row errors

    private static let long = #"""# + String(repeating: "n", count: 256) + #"""#

    /// One defect for each row error, in the order they are checked.
    private static let defects: [(error: BackupRowError, member: String, value: String?)] = [
        (.invalidID, "id", #""5c0a1b2c""#),
        (.invalidGame, "game", #""MTG""#),
        (.invalidName, "name", long),
        (.invalidSetCode, "set_code", "5"),
        (.invalidCollectorNumber, "collector_number", "true"),
        (.invalidPrintID, "catalog_print_id", #""not-a-uuid""#),
        (.invalidFinish, "finish", #""Foil""#),
        (.invalidCondition, "condition", #""excellent""#),
        (.invalidNotes, "notes", "[]"),
        (.invalidTimestamp, "updated_at", #""2026-06-01T09:59:59Z""#),
    ]

    @Test func onlyTheFirstRowErrorIsReported() throws {
        for (index, defect) in Self.defects.enumerated() {
            let id = defect.error == .invalidID ? nil : UUID(uuidString: BackupText.id)
            let expected = BackupReadRow(index: 0, copyID: id, copy: nil, error: defect.error)
            #expect(try row([defect.member: defect.value]) == expected)
            let later = Self.defects[index...].reduce(into: [String: String?]()) { $0[$1.member] = $1.value }
            #expect(try row(later) == expected)
        }
        // A print on another game's copy comes after the print id's own error and before the finish's.
        for game in ["pokemon", "lorcana", "yugioh", "other"] {
            #expect(try row(["game": #""\#(game)""#, "finish": "1"]).error == .printGameMismatch)
        }
        #expect(try row(["game": #""pokemon""#, "catalog_print_id": "1"]).error == .invalidPrintID)
        #expect(try row(["game": #""pokemon""#, "catalog_print_id": #""  ""#]).error == nil)
    }

    @Test(arguments: ["1", "null", #""x""#, "[]", "[{}]", "true"])
    func anElementThatIsNotAnObjectIsNoCopy(_ element: String) {
        #expect(read(copies: [BackupText.copy(), element]).rows.last == BackupReadRow(index: 1, copyID: nil, copy: nil, error: .invalidCopy))
    }

    @Test func theRowErrorsAreInChangeTwosOrder() {
        #expect(BackupRowError.allCases.map(\.rawValue) == [
            "invalid_copy", "invalid_id", "invalid_game", "invalid_name", "invalid_set_code", "invalid_collector_number",
            "invalid_print_id", "print_game_mismatch", "invalid_finish", "invalid_condition", "invalid_notes", "invalid_timestamp",
        ])
    }

    @Test(arguments: [
        ("id", .invalidID), ("game", .invalidGame), ("name", .invalidName), ("finish", .invalidFinish), ("condition", .invalidCondition),
        ("inserted_at", .invalidTimestamp), ("updated_at", .invalidTimestamp),
    ] as [(String, BackupRowError)])
    func aRequiredMemberMayBeNeitherAbsentNorNull(_ member: String, _ error: BackupRowError) throws {
        #expect(try row([member: nil]).error == error)
        #expect(try row([member: "null"]).error == error)
    }

    @Test(arguments: ["set_code", "collector_number", "catalog_print_id", "notes"])
    func aNullableMemberReadsAsNullWhenAbsentNullOrBlank(_ member: String) throws {
        for value in [nil, "null", #""""#, #"" \t\u3000""#] as [String?] {
            let copy = try #require(try row([member: value]).copy)
            let values = ["set_code": copy.setCode, "collector_number": copy.collectorNumber, "notes": copy.notes,
                          "catalog_print_id": copy.catalogPrintID.map(CopyID.text)]
            #expect(values[member] == .some(nil))
        }
    }

    @Test(arguments: [
        ("game", #"" mtg""#, .invalidGame), ("game", #""mtg ""#, .invalidGame), ("game", #""magic""#, .invalidGame),
        ("finish", #""FOIL""#, .invalidFinish), ("finish", #""foil ""#, .invalidFinish), ("finish", #""foil\u0000""#, .invalidFinish),
        ("condition", #""Near_Mint""#, .invalidCondition), ("condition", #""nearMint""#, .invalidCondition),
        ("id", #"" 5c0a1b2c-3d4e-4f50-8a61-7b8c9d0e1f20""#, .invalidID), ("id", #""5c0a1b2c3d4e4f508a617b8c9d0e1f20""#, .invalidID),
        ("id", #""00000000-0000-0000-0000-000000000000""#, .invalidID), ("id", #""5c0a1b2c-3d4e-4f50-8a61-7b8c9d0e1f2g""#, .invalidID),
        ("id", #""5c0a1b2c-3d4e-4f50-8a617-b8c9d0e1f20""#, .invalidID),
        ("catalog_print_id", #""b14fae632e8249c18e62d84a65f27479""#, .invalidPrintID),
    ] as [(String, String, BackupRowError)])
    func tokensAndIDsAreComparedExactly(_ member: String, _ value: String, _ error: BackupRowError) throws {
        #expect(try row([member: value]).error == error)
    }

    /// Only a copy id and an account may not be the nil UUID.
    @Test func theNilPrintIDIsReadAsAnID() throws {
        let read = try row(["catalog_print_id": #""00000000-0000-0000-0000-000000000000""#])
        #expect(read.error == nil)
        #expect(read.copy?.catalogPrintID == UUID(uuid: UUID_NULL))
    }

    @Test func everyTokenIsRead() throws {
        for game in ["mtg", "pokemon", "lorcana", "yugioh", "other"] {
            #expect(try row(["game": #""\#(game)""#, "catalog_print_id": "null"]).copy?.game == game)
        }
        for finish in ["nonfoil", "foil", "etched", "unknown"] {
            #expect(try row(["finish": #""\#(finish)""#]).copy?.finish.rawValue == finish)
        }
        for condition in ["mint", "near_mint", "light_played", "moderately_played", "heavily_played", "damaged"] {
            #expect(try row(["condition": #""\#(condition)""#]).copy?.condition.rawValue == condition)
        }
    }

    // Text

    @Test func textIsNormalized() throws {
        let copy = try #require(try row([
            "id": #""5C0A1B2C-3D4E-4F50-8A61-7B8C9D0E1F20""#, "name": #""\u3000 Bolt  of e\u0301\u200b\n""#,
            "set_code": #"" stßıİ ""#, "collector_number": #""\t10 5a ""#,
            "catalog_print_id": #"" B14FAE63-2E82-49C1-8E62-D84A65F27479 ""#, "notes": #""\r\n a\nb \u2028""#,
        ]).copy)
        #expect(CopyID.text(copy.id) == BackupText.id)
        #expect(scalars(copy.name) == scalars("Bolt  of e\u{301}\u{200B}"))
        #expect(scalars(copy.setCode) == scalars("STSSIİ"))
        #expect(scalars(copy.collectorNumber) == scalars("10 5a"))
        #expect(copy.catalogPrintID.map(CopyID.text) == "b14fae63-2e82-49c1-8e62-d84a65f27479")
        #expect(scalars(copy.notes) == scalars("a\nb"))
    }

    @Test(arguments: [
        ("name", .invalidName), ("set_code", .invalidSetCode), ("collector_number", .invalidCollectorNumber), ("notes", .invalidNotes),
    ] as [(String, BackupRowError)])
    func textHoldsAtMost255CodePointsAfterTrimming(_ member: String, _ error: BackupRowError) throws {
        for character in ["n", "\u{1F600}", "e\u{301}"] {
            let text = String(repeating: character, count: 255 / character.unicodeScalars.count)
            let padding = String(repeating: "x", count: 255 - text.unicodeScalars.count)
            #expect(try row([member: #""  \#(padding)\#(text)  ""#]).error == nil)
            #expect(try row([member: #""\#(padding)\#(text)x""#]).error == error)
        }
        #expect(try row([member: #""a\u0000b""#]).error == error)
        #expect(try row([member: #""a\ud800b""#]).error == error)
        #expect(try row([member: #""\udc00""#]).error == error)
        #expect(try row([member: "1"]).error == error)
    }

    @Test func theSetCodesLengthIsTakenAfterUpperCasing() throws {
        #expect(try row(["set_code": #""\#(String(repeating: "ß", count: 128))""#]).error == .invalidSetCode)
        #expect(try row(["set_code": #""\#(String(repeating: "ß", count: 127))""#]).copy?.setCode == String(repeating: "S", count: 254))
    }

    @Test(arguments: [#""""#, #""  \u00a0""#])
    func aBlankNameIsInvalid(_ name: String) throws {
        #expect(try row(["name": name]).error == .invalidName)
    }

    /// `Copy` normalizes what it stores, so what the reader gives must already be so.
    @Test func aReadCopyIsStoredAsRead() throws {
        for value in UInt32(0)...0x10FFFF {
            guard let scalar = Unicode.Scalar(value) else { continue }
            if scalar.properties.isWhitespace != PortabilityText.trimSet.contains(scalar) { Issue.record("U+\(String(value, radix: 16))") }
        }
        for value in UInt32(0)...0x1FFFF {
            guard let scalar = Unicode.Scalar(value) else { continue }
            let upper = TextCase.upper(String(scalar))
            if !PortabilityText.isSame(TextCase.upper(upper), upper) { Issue.record("U+\(String(value, radix: 16))") }
        }
        let text = #"" \u00e9 e\u0301 ßŉΐᾳ \u0345 ""#
        let copy = try #require(try row(["name": text, "set_code": text, "collector_number": text, "notes": text]).copy)
        #expect(copy.normalized().isSame(as: copy))
    }

    // Unknown members

    @Test func unknownMembersAreIgnored() throws {
        let copy = BackupText.copy(["Name": "1", "quantity": "4", "extra": #"{"id":[1,null]}"#])
        let document = read(["Account": "1", "extra": #"{"copies":[{}]}"#], copies: [copy])
        #expect(document == read())
    }

    // Timestamps

    @Test(arguments: [
        "0001-01-01T00:00:00Z", "1582-10-10T00:00:00Z", "1600-02-29T00:00:00Z", "2024-02-29T23:59:59Z", "9999-12-31T23:59:59Z",
    ])
    func aRealTimestampReads(_ text: String) throws {
        let copy = try #require(try row(["inserted_at": #""\#(text)""#, "updated_at": #""\#(text)""#]).copy)
        #expect(Timestamp.string(from: copy.insertedAt) == text)
        #expect(copy.updatedAt == copy.insertedAt)
    }

    @Test(arguments: [
        "1500-02-29T00:00:00Z", "2025-02-29T00:00:00Z", "0000-01-01T00:00:00Z", "2026-06-01T24:00:00Z", "2026-06-01T23:60:00Z",
        "2026-06-01T23:59:60Z", "2026-00-01T00:00:00Z", "2026-13-01T00:00:00Z", "2026-06-31T00:00:00Z", "2026-06-00T00:00:00Z",
        "2026-06-01T10:00:00.5Z", "2026-06-01T10:00:00+00:00", "2026-06-01 10:00:00Z", "2026-06-01t10:00:00z", "2026-06-01T10:00:00",
        " 2026-06-01T10:00:00Z", "2026-6-01T10:00:00Z", "+026-06-01T10:00:00Z", "２026-06-01T10:00:00Z", "",
    ])
    func anythingElseIsNoTimestamp(_ text: String) throws {
        #expect(try row(["inserted_at": #""\#(text)""#, "updated_at": #""9999-12-31T23:59:59Z""#]).error == .invalidTimestamp)
        #expect(try row(["inserted_at": #""0001-01-01T00:00:00Z""#, "updated_at": #""\#(text)""#]).error == .invalidTimestamp)
    }

    @Test func aCopyMayNotChangeBeforeItWasAdded() throws {
        #expect(try row(["inserted_at": #""2026-06-01T10:00:01Z""#]).error == .invalidTimestamp)
        #expect(try row(["updated_at": #""2026-06-01T10:00:01Z""#]).error == nil)
    }

    // Records

    @Test func readRowsCompareByCodePoint() throws {
        let composed = try row(["name": #""\u00e9""#]), decomposed = try row(["name": #""e\u0301""#])
        #expect(composed != decomposed)
        #expect(try composed == row(["name": #""\u00e9""#]))
        #expect(composed != BackupReadRow(index: 1, copyID: composed.copyID, copy: composed.copy, error: nil))
        #expect(read(copies: [BackupText.copy(["notes": #""\u00e9""#])]) != read(copies: [BackupText.copy(["notes": #""e\u0301""#])]))
    }

    @Test func theFormatsConstants() throws {
        #expect(BackupFormat.formatName == "grimoire-collection-backup")
        #expect(BackupFormat.version == 1)
        #expect(BackupFormat.maxFileBytes == 67_108_864)
        #expect(BackupFormat.maxCopies == 100_000)
        #expect(BackupFormat.maxTextCodePoints == 255)
        #expect(BackupFormat.fileExtension == "grimoirebackup")
        #expect(BackupFormat.mediaType == "application/vnd.grimoire.collection-backup+json")
        #expect(BackupFormat.typeIdentifier == "app.grimoire.collection-backup")
        let lastSecond = try #require(Timestamp.date(from: "2026-12-08T23:59:59Z"))
        #expect(BackupFormat.fileName(exportedAt: lastSecond) == "grimoire-2026-12-08.grimoirebackup")
        #expect(BackupFormat.fileName(exportedAt: lastSecond.addingTimeInterval(1)) == "grimoire-2026-12-09.grimoirebackup")
    }
}
