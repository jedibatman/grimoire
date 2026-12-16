// This change's events (design, Decision 18 and Event Table, and the `ios-application`
// requirement "Collection Usage Events"): each struct's name, encoded payload keys, value
// kinds, and token cases equal its `// payload:` comment, the comment equals its table row,
// and every payload fits the log's limits at its largest values.
import Foundation
import Testing
@testable import GrimoireEvents

struct CollectionEventsTests {
    /// One event struct with its table row, payloads covering every token case, and a payload
    /// at its largest values (the longest token of each key and the longest integer text).
    struct Case: CustomTestStringConvertible, Sendable {
        let structName: String
        let name: EventName
        let schemaVersion: Int
        let row: (name: String, payload: String)
        let samples: [EventPayload]
        let largest: EventPayload
        let tokens: [String: [String]]   // each token key's EventToken.allCases raw values

        var testDescription: String { structName }
    }

    /// The integer with the longest JSON text.
    static let wide = Int.min

    /// The case of `T` with the longest raw value.
    static func longest<T: EventToken>(_: T.Type) -> T {
        T.allCases.max { $0.rawValue.utf8.count < $1.rawValue.utf8.count }!
    }

    /// The `index`th case of `T`, cycling, so `count` samples cover every case of each key.
    static func nth<T: EventToken>(_ index: Int) -> T {
        let all = Array(T.allCases)
        return all[index % all.count]
    }

    static func raws<T: EventToken>(_: T.Type) -> [String] { T.allCases.map(\.rawValue) }

    static let cases: [Case] = [
        Case(
            structName: "CatalogSearched", name: CatalogSearched.name, schemaVersion: CatalogSearched.schemaVersion,
            row: ("catalog_search", "`surface` token: `search`, `quick_add`; `result_count` int; `query_length` int; `filter_count` int; `substring_matches` int; `duration_ms` int"),
            samples: CatalogSearched.Surface.allCases.map {
                CatalogSearched(surface: $0, resultCount: 50, queryLength: 4, filterCount: 1, substringMatches: 3, durationMs: 40).payload
            },
            largest: CatalogSearched(
                surface: longest(CatalogSearched.Surface.self), resultCount: wide, queryLength: wide, filterCount: wide,
                substringMatches: wide, durationMs: wide).payload,
            tokens: ["surface": raws(CatalogSearched.Surface.self)]),
        Case(
            structName: "CardViewed", name: CardViewed.name, schemaVersion: CardViewed.schemaVersion,
            row: ("card_viewed", "`source` token: `search`, `collection`, `quick_add`, `scan`; `print_count` int; `online` bool"),
            samples: CardViewed.Source.allCases.map { CardViewed(source: $0, printCount: 12, online: true).payload },
            largest: CardViewed(source: longest(CardViewed.Source.self), printCount: wide, online: false).payload,
            tokens: ["source": raws(CardViewed.Source.self)]),
        Case(
            structName: "CopyAdded", name: CopyAdded.name, schemaVersion: CopyAdded.schemaVersion,
            row: ("copy_added", "`source` token: `search`, `quick_add`, `collection`, `scan`, `import`; `count` int; `finish` token: `nonfoil`, `foil`, `etched`; `condition` token: `mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, `damaged`; `finish_fell_back` bool"),
            samples: (0..<6).map {
                CopyAdded(source: nth($0), count: 1, finish: nth($0), condition: nth($0), finishFellBack: false).payload
            },
            largest: CopyAdded(
                source: longest(CopyAdded.Source.self), count: wide, finish: longest(CopyAdded.Finish.self),
                condition: longest(CopyAdded.Condition.self), finishFellBack: false).payload,
            tokens: [
                "source": raws(CopyAdded.Source.self), "finish": raws(CopyAdded.Finish.self),
                "condition": raws(CopyAdded.Condition.self),
            ]),
        Case(
            structName: "CopyEdited", name: CopyEdited.name, schemaVersion: CopyEdited.schemaVersion,
            row: ("copy_edited", "`scope` token: `group`, `copy`; `source` token: `collection`, `scan`; `copy_count` int; `quantity_delta` int; `print_changed` bool; `finish_changed` bool; `condition_changed` bool; `notes_changed` bool"),
            samples: (0..<2).map {
                CopyEdited(
                    scope: nth($0), source: nth($0), copyCount: 3, quantityDelta: -1, printChanged: true, finishChanged: false,
                    conditionChanged: true, notesChanged: false).payload
            },
            largest: CopyEdited(
                scope: longest(CopyEdited.Scope.self), source: longest(CopyEdited.Source.self), copyCount: wide,
                quantityDelta: wide, printChanged: false, finishChanged: false, conditionChanged: false, notesChanged: false).payload,
            tokens: ["scope": raws(CopyEdited.Scope.self), "source": raws(CopyEdited.Source.self)]),
        Case(
            structName: "CopyDeleted", name: CopyDeleted.name, schemaVersion: CopyDeleted.schemaVersion,
            row: ("copy_deleted", "`scope` token: `group`, `copy`; `source` token: `collection`, `scan`; `copy_count` int"),
            samples: (0..<2).map { CopyDeleted(scope: nth($0), source: nth($0), copyCount: 2).payload },
            largest: CopyDeleted(scope: longest(CopyDeleted.Scope.self), source: longest(CopyDeleted.Source.self), copyCount: wide).payload,
            tokens: ["scope": raws(CopyDeleted.Scope.self), "source": raws(CopyDeleted.Source.self)]),
        Case(
            structName: "Undo", name: Undo.name, schemaVersion: Undo.schemaVersion,
            row: ("undo", "`source` token: `search`, `quick_add`, `collection`, `scan`; `removed` int; `changed` int; `missing` int"),
            samples: Undo.Source.allCases.map { Undo(source: $0, removed: 1, changed: 0, missing: 0).payload },
            largest: Undo(source: longest(Undo.Source.self), removed: wide, changed: wide, missing: wide).payload,
            tokens: ["source": raws(Undo.Source.self)]),
        Case(
            structName: "CollectionViewChanged", name: CollectionViewChanged.name, schemaVersion: CollectionViewChanged.schemaVersion,
            row: ("collection_view_changed", "`sort` token: `name`, `value`, `recent`; `filter_count` int; `searching` bool; `group_count` int"),
            samples: CollectionViewChanged.Sort.allCases.map {
                CollectionViewChanged(sort: $0, filterCount: 2, searching: true, groupCount: 15).payload
            },
            largest: CollectionViewChanged(sort: longest(CollectionViewChanged.Sort.self), filterCount: wide, searching: false, groupCount: wide).payload,
            tokens: ["sort": raws(CollectionViewChanged.Sort.self)]),
        Case(
            structName: "RefreshDone", name: RefreshDone.name, schemaVersion: RefreshDone.schemaVersion,
            row: ("refresh_done", "`trigger` token: `schedule`, `manual`, `view`; `outcome` token: `completed`, `offline`, `rate_limited`, `failed`, `interrupted`; `requested` int; `updated` int; `not_found` int; `batches` int; `duration_ms` int"),
            samples: (0..<5).map {
                RefreshDone(trigger: nth($0), outcome: nth($0), requested: 150, updated: 148, notFound: 2, batches: 2, durationMs: 900).payload
            },
            largest: RefreshDone(
                trigger: longest(RefreshDone.Trigger.self), outcome: longest(RefreshDone.Outcome.self), requested: wide, updated: wide,
                notFound: wide, batches: wide, durationMs: wide).payload,
            tokens: ["trigger": raws(RefreshDone.Trigger.self), "outcome": raws(RefreshDone.Outcome.self)]),
        Case(
            structName: "ImageCacheCleared", name: ImageCacheCleared.name, schemaVersion: ImageCacheCleared.schemaVersion,
            row: ("image_cache_cleared", "`removed_mb` int"),
            samples: [ImageCacheCleared(removedMb: 120).payload],
            largest: ImageCacheCleared(removedMb: wide).payload,
            tokens: [:]),
    ]

    static let source: String = {
        let url = URL(filePath: #filePath)
            .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
            .appending(path: "Sources/GrimoireEvents/CollectionEvents.swift")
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

    @Test func collectionEventsHoldsTheNineEventsOfTheTable() {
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
            #expect(values.count == Set(values).count, "\(key)")
            #expect(declared[key] == .token(Set(values)), "\(key)")
        }
        #expect(Set(declared.compactMap { key, kind in if case .token = kind { key } else { nil } }) == Set(event.tokens.keys))

        for sample in event.samples + [event.largest] {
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
        for (key, values) in event.tokens {
            let sampled = event.samples.compactMap { sample -> String? in
                if case .token(let token) = sample.values[key] { token } else { nil }
            }
            #expect(Set(sampled) == Set(values), "\(key)")
        }
    }

    @Test(arguments: cases)
    func everyPayloadFitsTheLimitsAtItsLargestValues(_ event: Case) throws {
        #expect(event.largest.isValid)
        #expect(event.largest.keys.count <= EventLimits.payloadKeys)
        let bytes = try event.largest.jsonText().utf8.count
        #expect(bytes < EventLimits.payloadBytes, "\(bytes) bytes")
        for sample in event.samples {
            #expect(try sample.jsonText().utf8.count <= bytes)
        }
    }

    @Test func copyEditedHoldsEightKeysTheMostTheLogAllows() {
        let payload = CopyEdited(
            scope: .group, source: .collection, copyCount: 4, quantityDelta: 2, printChanged: true, finishChanged: true,
            conditionChanged: true, notesChanged: true).payload
        #expect(payload.keys.count == 8)
        #expect(payload.keys.count == EventLimits.payloadKeys)
        #expect(payload.isValid)
    }

    @Test func encodedPayloadsUseTheTableKeys() throws {
        #expect(
            try CatalogSearched(surface: .quickAdd, resultCount: 8, queryLength: 4, filterCount: 0, substringMatches: 2, durationMs: 40)
                .payload.jsonText()
                == #"{"duration_ms":40,"filter_count":0,"query_length":4,"result_count":8,"substring_matches":2,"surface":"quick_add"}"#)
        #expect(
            try CardViewed(source: .quickAdd, printCount: 3, online: false).payload.jsonText()
                == #"{"online":false,"print_count":3,"source":"quick_add"}"#)
        #expect(
            try CopyAdded(source: .imported, count: 1, finish: .nonfoil, condition: .nearMint, finishFellBack: false).payload.jsonText()
                == #"{"condition":"near_mint","count":1,"finish":"nonfoil","finish_fell_back":false,"source":"import"}"#)
        #expect(
            try CopyEdited(
                scope: .copy, source: .scan, copyCount: 1, quantityDelta: 0, printChanged: false, finishChanged: true,
                conditionChanged: false, notesChanged: true
            ).payload.jsonText()
                == #"{"condition_changed":false,"copy_count":1,"finish_changed":true,"notes_changed":true,"print_changed":false,"quantity_delta":0,"scope":"copy","source":"scan"}"#)
        #expect(
            try CopyDeleted(scope: .group, source: .collection, copyCount: 3).payload.jsonText()
                == #"{"copy_count":3,"scope":"group","source":"collection"}"#)
        #expect(
            try Undo(source: .search, removed: 1, changed: 2, missing: 0).payload.jsonText()
                == #"{"changed":2,"missing":0,"removed":1,"source":"search"}"#)
        #expect(
            try CollectionViewChanged(sort: .recent, filterCount: 1, searching: false, groupCount: 15).payload.jsonText()
                == #"{"filter_count":1,"group_count":15,"searching":false,"sort":"recent"}"#)
        #expect(
            try RefreshDone(trigger: .schedule, outcome: .rateLimited, requested: 150, updated: 75, notFound: 0, batches: 2, durationMs: 900)
                .payload.jsonText()
                == #"{"batches":2,"duration_ms":900,"not_found":0,"outcome":"rate_limited","requested":150,"trigger":"schedule","updated":75}"#)
        #expect(try ImageCacheCleared(removedMb: 120).payload.jsonText() == #"{"removed_mb":120}"#)
    }
}
