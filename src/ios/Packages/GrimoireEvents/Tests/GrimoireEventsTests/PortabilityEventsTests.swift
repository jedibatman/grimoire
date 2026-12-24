// The export and import events (`ios-application` requirement "Portability Usage Events"): each
// struct's name, encoded payload keys, value kinds, and token cases equal its `// payload:`
// comment, the comment equals its table row, and every payload fits the log's limits.
import Foundation
import Testing
@testable import GrimoireEvents

struct PortabilityEventsTests {
    typealias Case = CollectionEventsTests.Case

    private static let wide = CollectionEventsTests.wide
    private static let kinds = ["backup", "manabox_csv"]
    private static let modes = ["merge", "replace", "add"]

    private static func longest<T: EventToken>(_ type: T.Type) -> T { CollectionEventsTests.longest(type) }
    private static func nth<T: EventToken>(_ index: Int) -> T { CollectionEventsTests.nth(index) }
    private static func raws<T: EventToken>(_ type: T.Type) -> [String] { CollectionEventsTests.raws(type) }

    static let cases: [Case] = [
        Case(
            structName: "ImportPreviewed", name: ImportPreviewed.name, schemaVersion: ImportPreviewed.schemaVersion,
            row: ("import_previewed", "`kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`; `complete` bool; `item_count` int; `file_issue` token: `none`, `file_too_large`, `invalid_encoding`, `malformed_json`, `unsupported_format`, `newer_version`, `unsupported_version`, `invalid_document`, `too_many_copies`, `duplicate_copy_id`, `no_importable_copies`, `row_errors_block_replace`, `malformed_csv`, `unsupported_csv_header`, `too_many_rows`, `empty_import`, `import_too_large`, `no_importable_rows`"),
            samples: (0..<18).map {
                ImportPreviewed(kind: nth($0), mode: nth($0), complete: $0 == 0, itemCount: 3, fileIssue: nth($0)).payload
            },
            largest: ImportPreviewed(
                kind: longest(ImportKind.self), mode: longest(ImportMode.self), complete: false, itemCount: wide,
                fileIssue: longest(ImportPreviewed.FileIssue.self)).payload,
            tokens: ["kind": raws(ImportKind.self), "mode": raws(ImportMode.self), "file_issue": raws(ImportPreviewed.FileIssue.self)]),
        Case(
            structName: "ImportDone", name: ImportDone.name, schemaVersion: ImportDone.schemaVersion,
            row: ("import_done", "`kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`; `created_count` int; `updated_count` int; `deleted_count` int; `skipped_count` int; `safety_backup` bool; `elapsed_ms` int"),
            samples: (0..<3).map {
                ImportDone(
                    kind: nth($0), mode: nth($0), createdCount: 2, updatedCount: 1, deletedCount: 40, skippedCount: 0,
                    safetyBackup: true, elapsedMs: 900).payload
            },
            largest: ImportDone(
                kind: longest(ImportKind.self), mode: longest(ImportMode.self), createdCount: wide, updatedCount: wide,
                deletedCount: wide, skippedCount: wide, safetyBackup: false, elapsedMs: wide).payload,
            tokens: ["kind": raws(ImportKind.self), "mode": raws(ImportMode.self)]),
        Case(
            structName: "ImportStale", name: ImportStale.name, schemaVersion: ImportStale.schemaVersion,
            row: ("import_stale", "`kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`"),
            samples: (0..<3).map { ImportStale(kind: nth($0), mode: nth($0)).payload },
            largest: ImportStale(kind: longest(ImportKind.self), mode: longest(ImportMode.self)).payload,
            tokens: ["kind": raws(ImportKind.self), "mode": raws(ImportMode.self)]),
        Case(
            structName: "ImportCancelled", name: ImportCancelled.name, schemaVersion: ImportCancelled.schemaVersion,
            row: ("import_cancelled", "`kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`; `complete` bool"),
            samples: (0..<3).map { ImportCancelled(kind: nth($0), mode: nth($0), complete: true).payload },
            largest: ImportCancelled(kind: longest(ImportKind.self), mode: longest(ImportMode.self), complete: false).payload,
            tokens: ["kind": raws(ImportKind.self), "mode": raws(ImportMode.self)]),
        Case(
            structName: "ImportFailed", name: ImportFailed.name, schemaVersion: ImportFailed.schemaVersion,
            row: ("import_failed", "`kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`; `stage` token: `safety_backup`, `write`"),
            samples: (0..<3).map { ImportFailed(kind: nth($0), mode: nth($0), stage: nth($0)).payload },
            largest: ImportFailed(
                kind: longest(ImportKind.self), mode: longest(ImportMode.self), stage: longest(ImportFailed.Stage.self)).payload,
            tokens: ["kind": raws(ImportKind.self), "mode": raws(ImportMode.self), "stage": raws(ImportFailed.Stage.self)]),
    ]

    private static let source: String = {
        let url = URL(filePath: #filePath)
            .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
            .appending(path: "Sources/GrimoireEvents/PortabilityEvents.swift")
        return (try? String(contentsOf: url, encoding: .utf8)) ?? ""
    }()

    @Test func theFileHoldsTheFiveEventsOfTheTableEachWithItsComment() throws {
        let declared = Self.source.matches(of: /public struct (\w+): UsageEvent \{\n    \/\/ payload: ([^\n]+)\n/)
        #expect(declared.map { String($0.1) } == Self.cases.map(\.structName))
        #expect(declared.map { String($0.2) } == Self.cases.map(\.row.payload))
        #expect(Self.source.matches(of: /: UsageEvent\b/).count == Self.cases.count)
    }

    @Test(arguments: cases)
    func eachEventMatchesItsTableRow(_ event: Case) throws {
        #expect(event.name.rawValue == event.row.name)
        #expect(event.name.isValid)
        #expect(event.schemaVersion == 1)

        let tabled = try parsePayloadCell(event.row.payload)
        for (key, kind) in tabled {
            if case .token(let values) = kind {
                #expect(event.tokens[key].map(Set.init) == values, "\(key)")
            } else {
                #expect(event.tokens[key] == nil, "\(key)")
            }
        }

        for sample in event.samples + [event.largest] {
            #expect(sample.isValid)
            #expect(sample.keys == tabled.keys.sorted())
            for (key, value) in sample.values {
                switch (value, tabled[key]) {
                case (.int, .int), (.number, .number), (.bool, .bool): break
                case (.token(let token), .token(let allowed)): #expect(allowed.contains(token), "\(key) \(token)")
                default: Issue.record("\(key) is \(value), tabled \(String(describing: tabled[key]))")
                }
            }
        }
        for (key, values) in event.tokens {
            let sampled = event.samples.compactMap { sample -> String? in
                if case .token(let token) = sample.values[key] { token } else { nil }
            }
            #expect(Set(sampled) == Set(values), "\(key)")
        }
    }

    @Test(arguments: cases)
    func everyPayloadFitsTheLimitsAtItsLargestValues(_ event: Case) throws {
        #expect(event.largest.keys.count <= EventLimits.payloadKeys)
        #expect(try event.largest.jsonText().utf8.count < EventLimits.payloadBytes)
    }

    @Test func tokensAreInTheTablesOrder() {
        #expect(ImportKind.allCases.map(\.rawValue) == Self.kinds)
        #expect(ImportMode.allCases.map(\.rawValue) == Self.modes)
        #expect(ImportFailed.Stage.allCases.map(\.rawValue) == ["safety_backup", "write"])
        #expect(ImportPreviewed.FileIssue.allCases.first == .noIssue)
        #expect(ImportPreviewed.FileIssue.allCases.count == 18)
    }

    /// Every value is its own, so a value set under another's key shows.
    @Test func eachValueIsEncodedUnderItsOwnKey() throws {
        #expect(
            try ImportPreviewed(kind: .manaBoxCSV, mode: .add, complete: false, itemCount: 7, fileIssue: .malformedCSV).payload.jsonText()
                == #"{"complete":false,"file_issue":"malformed_csv","item_count":7,"kind":"manabox_csv","mode":"add"}"#)
        #expect(
            try ImportPreviewed(kind: .backup, mode: .merge, complete: true, itemCount: 7, fileIssue: .noIssue).payload.jsonText()
                == #"{"complete":true,"file_issue":"none","item_count":7,"kind":"backup","mode":"merge"}"#)
        #expect(
            try ImportDone(
                kind: .backup, mode: .replace, createdCount: 2, updatedCount: 3, deletedCount: 40, skippedCount: 5, safetyBackup: true,
                elapsedMs: 900
            ).payload.jsonText()
                == #"{"created_count":2,"deleted_count":40,"elapsed_ms":900,"kind":"backup","mode":"replace","safety_backup":true,"skipped_count":5,"updated_count":3}"#)
        #expect(
            try ImportDone(
                kind: .manaBoxCSV, mode: .add, createdCount: 6, updatedCount: 0, deletedCount: 0, skippedCount: 1, safetyBackup: false,
                elapsedMs: 80
            ).payload.jsonText()
                == #"{"created_count":6,"deleted_count":0,"elapsed_ms":80,"kind":"manabox_csv","mode":"add","safety_backup":false,"skipped_count":1,"updated_count":0}"#)
        #expect(try ImportStale(kind: .backup, mode: .merge).payload.jsonText() == #"{"kind":"backup","mode":"merge"}"#)
        #expect(
            try ImportCancelled(kind: .backup, mode: .replace, complete: true).payload.jsonText()
                == #"{"complete":true,"kind":"backup","mode":"replace"}"#)
        #expect(
            try ImportCancelled(kind: .manaBoxCSV, mode: .add, complete: false).payload.jsonText()
                == #"{"complete":false,"kind":"manabox_csv","mode":"add"}"#)
        #expect(
            try ImportFailed(kind: .manaBoxCSV, mode: .add, stage: .write).payload.jsonText()
                == #"{"kind":"manabox_csv","mode":"add","stage":"write"}"#)
    }
}
