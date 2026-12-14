// This change's events (design, Initial Event Table, and the `ios-application` requirement
// "App Usage Events"): each struct's name, encoded payload keys, value kinds, and token
// cases equal its `// payload:` comment, and the comment equals its table row.
import Foundation
import Testing
@testable import GrimoireEvents

/// A payload item's kind in the table grammar of Decision 9.
enum PayloadKind: Equatable {
    case int, number, bool
    case token(Set<String>)
}

/// Parses a Payload cell or `// payload:` comment: `none`, or items separated by `;`, each
/// `` `key` int ``, `` `key` number ``, `` `key` bool ``, or `` `key` token: `a`, `b` ``.
func parsePayloadCell(_ cell: String) throws -> [String: PayloadKind] {
    let trimmed = cell.trimmingCharacters(in: .whitespaces)
    if trimmed == "none" { return [:] }
    var items: [String: PayloadKind] = [:]
    for item in trimmed.split(separator: ";", omittingEmptySubsequences: false) {
        let text = item.trimmingCharacters(in: .whitespaces)
        guard let match = text.wholeMatch(of: /`([a-z][a-z0-9_]{0,31})` (int|number|bool|token: (.+))/) else {
            throw CellError(text: text)
        }
        let key = String(match.1)
        guard items[key] == nil else { throw CellError(text: text) }
        switch match.2 {
        case "int": items[key] = .int
        case "number": items[key] = .number
        case "bool": items[key] = .bool
        default:
            var tokens: Set<String> = []
            for token in String(match.3 ?? "").split(separator: ",", omittingEmptySubsequences: false) {
                let value = token.trimmingCharacters(in: .whitespaces)
                guard let span = value.wholeMatch(of: /`([a-z][a-z0-9_]{0,31})`/), tokens.insert(String(span.1)).inserted else {
                    throw CellError(text: text)
                }
            }
            items[key] = .token(tokens)
        }
    }
    return items
}

struct CellError: Error { let text: String }

struct AppEventsTests {
    /// One event struct with its table row and payloads covering every token case.
    struct Case: CustomTestStringConvertible, Sendable {
        let structName: String
        let name: EventName
        let schemaVersion: Int
        let row: (name: String, payload: String)
        let samples: [EventPayload]
        let tokens: [String: [String]]   // each token key's EventToken.allCases raw values

        var testDescription: String { structName }
    }

    static let cases: [Case] = [
        Case(
            structName: "AppOpened", name: AppOpened.name, schemaVersion: AppOpened.schemaVersion,
            row: ("app_opened", "`cold_start` bool; `new_session` bool"),
            samples: [AppOpened(coldStart: true, newSession: false).payload], tokens: [:]),
        Case(
            structName: "TabSelected", name: TabSelected.name, schemaVersion: TabSelected.schemaVersion,
            row: ("tab_selected", "`tab` token: `collection`, `search`, `scan`, `settings`"),
            samples: TabSelected.Tab.allCases.map { TabSelected(tab: $0).payload },
            tokens: ["tab": TabSelected.Tab.allCases.map(\.rawValue)]),
        Case(
            structName: "ExportDone", name: ExportDone.name, schemaVersion: ExportDone.schemaVersion,
            row: ("export_done", "`kind` token: `usage_events`, `backup`, `scan_records`; `item_count` int"),
            samples: ExportDone.Kind.allCases.map { ExportDone(kind: $0, itemCount: 2).payload },
            tokens: ["kind": ExportDone.Kind.allCases.map(\.rawValue)]),
        Case(
            structName: "UsageLogCleared", name: UsageLogCleared.name, schemaVersion: UsageLogCleared.schemaVersion,
            row: ("usage_log_cleared", "`removed_count` int"),
            samples: [UsageLogCleared(removedCount: 5).payload], tokens: [:]),
        Case(
            structName: "CatalogUpdated", name: CatalogUpdated.name, schemaVersion: CatalogUpdated.schemaVersion,
            row: ("catalog_updated", "`print_count` int; `unresolved_copies` int; `first_install` bool"),
            samples: [CatalogUpdated(printCount: 120_276, unresolvedCopies: 0, firstInstall: true).payload], tokens: [:]),
    ]

    static let source: String = {
        let url = URL(filePath: #filePath)
            .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
            .appending(path: "Sources/GrimoireEvents/AppEvents.swift")
        return (try? String(contentsOf: url, encoding: .utf8)) ?? ""
    }()

    /// The `// payload:` comment inside `public struct <structName>: UsageEvent`.
    static func payloadComment(of structName: String) -> String? {
        let lines = source.split(separator: "\n", omittingEmptySubsequences: false).map(String.init)
        guard let start = lines.firstIndex(where: { $0.hasPrefix("public struct \(structName): UsageEvent {") }) else { return nil }
        for line in lines[(start + 1)...] {
            if line.hasPrefix("public struct ") { return nil }
            let text = line.trimmingCharacters(in: .whitespaces)
            if text.hasPrefix("// payload: ") { return String(text.dropFirst("// payload: ".count)) }
        }
        return nil
    }

    @Test func appEventsHoldsTheFiveEventsOfTheTable() {
        let declared = Self.source.matches(of: /public struct (\w+): UsageEvent \{/).map { String($0.1) }
        #expect(declared == Self.cases.map(\.structName))
    }

    @Test(arguments: cases)
    func eachEventMatchesItsCommentAndTableRow(_ event: Case) throws {
        #expect(event.name.rawValue == event.row.name)
        #expect(event.name.isValid)
        #expect(event.schemaVersion == 1)

        let comment = try #require(Self.payloadComment(of: event.structName), "no // payload: comment")
        #expect(comment == event.row.payload)
        let declared = try parsePayloadCell(comment)
        let tabled = try parsePayloadCell(event.row.payload)
        #expect(declared == tabled)

        for (key, values) in event.tokens {
            #expect(declared[key] == .token(Set(values)), "\(key)")
        }
        #expect(Set(declared.compactMap { key, kind in if case .token = kind { key } else { nil } }) == Set(event.tokens.keys))

        for sample in event.samples {
            #expect(sample.isValid)
            #expect(sample.keys == declared.keys.sorted())
            for (key, value) in sample.values {
                switch (value, declared[key]) {
                case (.int, .int), (.number, .number), (.bool, .bool): break
                case (.token(let token), .token(let allowed)): #expect(allowed.contains(token), "\(key) \(token)")
                default: Issue.record("\(key) is \(value), declared \(String(describing: declared[key]))")
                }
            }
        }
        let sampledTokens = event.samples.flatMap { $0.values.compactMap { _, value in if case .token(let token) = value { token } else { nil } } }
        #expect(Set(sampledTokens) == Set(event.tokens.values.joined()))
    }

    @Test func encodedPayloadsUseTheTableKeys() throws {
        #expect(try AppOpened(coldStart: true, newSession: true).payload.jsonText() == #"{"cold_start":true,"new_session":true}"#)
        #expect(try TabSelected(tab: .search).payload.jsonText() == #"{"tab":"search"}"#)
        #expect(try ExportDone(kind: .usageEvents, itemCount: 2).payload.jsonText() == #"{"item_count":2,"kind":"usage_events"}"#)
        #expect(try UsageLogCleared(removedCount: 5).payload.jsonText() == #"{"removed_count":5}"#)
        #expect(
            try CatalogUpdated(printCount: 3, unresolvedCopies: 1, firstInstall: false).payload.jsonText()
                == #"{"first_install":false,"print_count":3,"unresolved_copies":1}"#)
    }

    @Test func theGrammarParserRefusesMalformedCells() throws {
        for cell in ["", "`a` string", "`a` int;", "`A` int", "`a` token: a, b", "`a` token: `a`, `a`", "`a` int; `a` bool", "None"] {
            #expect(throws: CellError.self, "\(cell)") { try parsePayloadCell(cell) }
        }
        #expect(try parsePayloadCell("none").isEmpty)
    }
}
