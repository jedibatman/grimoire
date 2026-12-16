// CollectionService.snapshot(_:) and changes() (task 6.6; design, Decisions 11 and 12, and the
// spec's "Phone Collection Valuation And Totals" and "Phone Collection Search And Filters").
import Foundation
import Testing
import GRDB
import GrimoireData
@testable import GrimoireCollection

@Suite struct SnapshotTests {
    let fixture: CollectionCatalogFixture
    let service: CollectionService

    init() throws {
        fixture = try CollectionCatalogFixture()
        service = CollectionService(user: fixture.user, catalog: fixture.effective)
    }

    private func id(_ n: Int) -> UUID { UUID(uuidString: copyID(n))! }

    private func decimal(_ text: String) -> Decimal {
        Decimal(string: text, locale: Locale(identifier: "en_US_POSIX"))!
    }

    /// Seven groups, twelve copies: three priced, one missing a finish, three missing a price.
    private func insertMixedCollection() async throws {
        try await fixture.insert([
            // 1. Lightning Bolt, M10, three Light Played foils, no foil price: priced at 3.06.
            makeCopy(copyID(1), name: "Lightning Bolt", setCode: "M10", print: CollectionCatalogFixture.foilMissing,
                     finish: .foil, condition: .lightPlayed, inserted: 0),
            makeCopy(copyID(2), name: "Lightning Bolt", setCode: "M10", print: CollectionCatalogFixture.foilMissing,
                     finish: .foil, condition: .lightPlayed, inserted: 1),
            makeCopy(copyID(3), name: "Lightning Bolt", setCode: "M10", print: CollectionCatalogFixture.foilMissing,
                     finish: .foil, condition: .lightPlayed, inserted: 2),
            // 2. Bolt Bend, two Mint nonfoils at 1.50: priced at 3.30.
            makeCopy(copyID(4), name: "Bolt Bend", setCode: "TST", print: CollectionCatalogFixture.nonfoilOnly,
                     condition: .mint, notes: "Binder 3", inserted: 3),
            makeCopy(copyID(5), name: "Bolt Bend", setCode: "TST", print: CollectionCatalogFixture.nonfoilOnly,
                     condition: .mint, notes: "Binder 3", inserted: 4),
            // 3. Counterspell, one Damaged etched at 3.75: priced at 1.125.
            makeCopy(copyID(6), name: "Counterspell", setCode: "M10E", print: CollectionCatalogFixture.allPrices,
                     finish: .etched, condition: .damaged, inserted: 5),
            // 4. Unknown finish with a print: missing_finish.
            makeCopy(copyID(7), name: "Ember Spark", setCode: "TST", print: CollectionCatalogFixture.allPrices,
                     finish: .unknown, inserted: 6),
            // 5. No USD price: missing_price.
            makeCopy(copyID(8), name: "Ember Spark", setCode: "TST", print: CollectionCatalogFixture.noUSD, inserted: 7),
            makeCopy(copyID(9), name: "Ember Spark", setCode: "TST", print: CollectionCatalogFixture.noUSD, inserted: 8),
            // 6. A print the catalog lacks: missing_price.
            makeCopy(copyID(10), name: "Lost Print", setCode: "OLD", print: CollectionCatalogFixture.absent, inserted: 9),
            // 7. A manual Pokémon copy: missing_price.
            makeCopy(copyID(11), game: "pokemon", name: "Pocket Critter", setCode: nil, collectorNumber: nil, print: nil,
                     notes: "binder 3 page 2", inserted: 10),
            makeCopy(copyID(12), game: "pokemon", name: "Pocket Critter", setCode: nil, collectorNumber: nil, print: nil,
                     notes: "binder 3 page 2", inserted: 11),
        ])
    }

    private var expectedTotals: CollectionTotals {
        CollectionTotals(
            copies: 12, groups: 7, priced: 3, missingFinish: 1, missingPrice: 3,
            valueUSD: decimal("7.485"), oldestPriceDate: CollectionCatalogFixture.sourceDate)
    }

    @Test func anEmptyCollection() async throws {
        let snapshot = try await service.snapshot(CollectionQuery())
        #expect(snapshot.groups.isEmpty)
        #expect(snapshot.matchingGroupCount == 0)
        #expect(snapshot.totals == CollectionTotals(
            copies: 0, groups: 0, priced: 0, missingFinish: 0, missingPrice: 0, valueUSD: 0, oldestPriceDate: nil))
    }

    @Test func totalsCountCopiesGroupsAndStatusesAndSumOnlyPricedEstimates() async throws {
        try await insertMixedCollection()
        let snapshot = try await service.snapshot(CollectionQuery())
        #expect(snapshot.totals == expectedTotals)
        #expect(snapshot.matchingGroupCount == 7)
        #expect(snapshot.groups.map(\.name) == [
            "Bolt Bend", "Counterspell", "Ember Spark", "Ember Spark", "Lightning Bolt", "Lost Print", "Pocket Critter",
        ])
        #expect(snapshot.groups.map(\.copyCount) == [2, 1, 2, 1, 3, 1, 2])
        // The two Ember Spark groups tie on name, set, and number; the finish token orders them.
        #expect(snapshot.groups[2].finish == .nonfoil)
        #expect(snapshot.groups[2].valuation.status == .missingPrice)
        #expect(snapshot.groups[3].finish == .unknown)
        #expect(snapshot.groups[3].valuation.status == .missingFinish)
    }

    @Test func theSnapshotIsSortedByTheQuery() async throws {
        try await insertMixedCollection()
        let byValue = try await service.snapshot(CollectionQuery(sort: .value))
        #expect(byValue.groups.prefix(3).map(\.name) == ["Bolt Bend", "Lightning Bolt", "Counterspell"])
        #expect(byValue.groups.prefix(3).map(\.valuation.estimatedValueUSD) == [decimal("3.30"), decimal("3.06"), decimal("1.125")])
        let recent = try await service.snapshot(CollectionQuery(sort: .recent))
        #expect(recent.groups.map(\.representativeID) == [11, 10, 8, 7, 6, 4, 1].map(id))
    }

    @Test func totalsDoNotChangeWithSearchOrFilters() async throws {
        try await insertMixedCollection()
        let queries = [
            CollectionQuery(text: "bolt"),
            CollectionQuery(text: "nothing matches this"),
            CollectionQuery(finishes: [.foil]),
            CollectionQuery(conditions: [.damaged]),
            CollectionQuery(price: .priced),
            CollectionQuery(price: .noPrice),
            CollectionQuery(text: "ember", sort: .value, finishes: [.unknown], conditions: [.nearMint], price: .noPrice),
        ]
        for query in queries {
            #expect(try await service.snapshot(query).totals == expectedTotals)
        }
    }

    @Test func searchMatchesNameSetCodeOrNotesIgnoringCase() async throws {
        try await insertMixedCollection()
        let bolt = try await service.snapshot(CollectionQuery(text: "BOLT"))
        #expect(bolt.groups.map(\.name) == ["Bolt Bend", "Lightning Bolt"])
        #expect(bolt.matchingGroupCount == 2)
        // Set code: M10 and M10E contain m10.
        let set = try await service.snapshot(CollectionQuery(text: "m10"))
        #expect(set.groups.map(\.name) == ["Counterspell", "Lightning Bolt"])
        // Notes: "Binder 3" and "binder 3 page 2".
        let notes = try await service.snapshot(CollectionQuery(text: "binder 3"))
        #expect(notes.groups.map(\.name) == ["Bolt Bend", "Pocket Critter"])
        let none = try await service.snapshot(CollectionQuery(text: "zzz"))
        #expect(none.groups.isEmpty)
        #expect(none.matchingGroupCount == 0)
    }

    @Test func searchLowerCasesAsTheWebsToLowerInvariant() async throws {
        try await fixture.insert([
            makeCopy(copyID(1), name: "\u{130}zzet Charm", print: nil),
            makeCopy(copyID(2), name: "\u{3A3}\u{3A3}", print: nil),
            makeCopy(copyID(3), name: "Trade Bait", print: nil, notes: "\u{130}zmir trade"),
        ])
        func found(_ text: String) async throws -> [UUID] {
            try await service.snapshot(CollectionQuery(text: text)).groups.map(\.representativeID)
        }
        // ToLowerInvariant keeps U+0130 on both sides, where Downcase gives i + U+0307.
        #expect(try await found("\u{130}z") == [id(1), id(3)])
        #expect(try await found("\u{130}ZM") == [id(3)])
        #expect(try await found("i\u{307}z").isEmpty)
        // A plain i does not match the dotted capital I, as on the web.
        #expect(try await found("iz").isEmpty)
        #expect(try await found("izz").isEmpty)
        // No final sigma: "ΣΣ" lowers to "σσ".
        #expect(try await found("\u{3C3}\u{3C3}") == [id(2)])
    }

    @Test func searchTextIsTrimmedThenCutTo200CodePoints() async throws {
        try await fixture.insert([
            makeCopy(copyID(1), name: String(repeating: "a", count: 200) + "z", print: nil),
            makeCopy(copyID(2), name: String(repeating: "a", count: 199) + "z", print: nil),
            makeCopy(copyID(3), name: "Bolt Bend", print: nil),
        ])
        // 201 code points after trimming: cut to 200 a's, which only the first name holds.
        let long = try await service.snapshot(CollectionQuery(text: " \t" + String(repeating: "a", count: 200) + "b \n"))
        #expect(long.groups.map(\.representativeID) == [id(1)])
        let padded = try await service.snapshot(CollectionQuery(text: "  bend  "))
        #expect(padded.groups.map(\.representativeID) == [id(3)])
        // Only spaces is no search.
        #expect(try await service.snapshot(CollectionQuery(text: "   ")).groups.count == 3)
    }

    @Test func withoutACatalogEveryGroupIsMissingPriceAndCatalogUnavailable() async throws {
        try await insertMixedCollection()
        let service = CollectionService(user: fixture.user, catalog: fixture.withoutCatalog)
        let snapshot = try await service.snapshot(CollectionQuery())
        #expect(snapshot.groups.count == 7)
        #expect(snapshot.groups.allSatisfy { $0.valuation.status == .missingPrice && $0.printState == .catalogUnavailable })
        #expect(snapshot.groups.allSatisfy { $0.print == nil })
        #expect(snapshot.totals == CollectionTotals(
            copies: 12, groups: 7, priced: 0, missingFinish: 0, missingPrice: 7, valueUSD: 0, oldestPriceDate: nil))
    }

    @Test func finishConditionAndPriceFilters() async throws {
        try await insertMixedCollection()
        let foil = try await service.snapshot(CollectionQuery(finishes: [.foil]))
        #expect(foil.groups.map(\.name) == ["Lightning Bolt"])
        let etchedOrUnknown = try await service.snapshot(CollectionQuery(finishes: [.etched, .unknown]))
        #expect(etchedOrUnknown.groups.map(\.name) == ["Counterspell", "Ember Spark"])
        let mintOrDamaged = try await service.snapshot(CollectionQuery(conditions: [.mint, .damaged]))
        #expect(mintOrDamaged.groups.map(\.name) == ["Bolt Bend", "Counterspell"])
        let priced = try await service.snapshot(CollectionQuery(price: .priced))
        #expect(priced.groups.map(\.name) == ["Bolt Bend", "Counterspell", "Lightning Bolt"])
        #expect(priced.matchingGroupCount == 3)
        // No Price holds missing_price and missing_finish groups.
        let noPrice = try await service.snapshot(CollectionQuery(price: .noPrice))
        #expect(noPrice.groups.map(\.valuation.status) == [.missingPrice, .missingFinish, .missingPrice, .missingPrice])
        #expect(noPrice.matchingGroupCount == 4)
        // Search and filters combine.
        let combined = try await service.snapshot(CollectionQuery(text: "bolt", price: .priced))
        #expect(combined.groups.count == 2)
        let narrowed = try await service.snapshot(CollectionQuery(text: "bolt", finishes: [.nonfoil]))
        #expect(narrowed.groups.map(\.name) == ["Bolt Bend"])
        #expect(narrowed.matchingGroupCount == 1)
    }

    @Test func oldestPriceDateIsTheOldestAmongPricedGroups() async throws {
        try await fixture.addOverlay(
            CollectionCatalogFixture.allPrices, fetchedAt: "2026-12-01T00:00:00Z", usd: "2.00", usdFoil: nil, usdEtched: nil)
        try await fixture.addOverlay(
            CollectionCatalogFixture.nonfoilOnly, fetchedAt: "2026-12-03T00:00:00Z", usd: "1.00", usdFoil: nil, usdEtched: nil)
        try await fixture.insert([
            makeCopy(copyID(1), print: CollectionCatalogFixture.allPrices),
            makeCopy(copyID(2), print: CollectionCatalogFixture.nonfoilOnly),
            // Unpriced, with the oldest date (the catalog's source date): not counted.
            makeCopy(copyID(3), print: CollectionCatalogFixture.noUSD),
        ])
        let snapshot = try await service.snapshot(CollectionQuery())
        #expect(snapshot.totals.oldestPriceDate == Timestamp.date(from: "2026-12-01T00:00:00Z"))
        #expect(snapshot.totals.valueUSD == decimal("3.00"))
    }

    @Test func copiesAreReadAsTheRecordReadsThem() async throws {
        try await insertMixedCollection()
        try await fixture.user.writer.write { db in
            try db.execute(sql: """
                INSERT INTO copies (id, game, name, set_code, collector_number, catalog_print_id, finish, condition, notes,
                  inserted_at, updated_at)
                VALUES ('00000000-0000-4000-8000-0000000000aa', 'other', ' Spaced ', ' ', NULL, NULL, 'unknown', 'damaged', ' ',
                  '2026-12-01T00:00:00Z', '2026-12-02T00:00:01Z')
                """)
        }
        let (fast, record) = try await fixture.user.writer.read { db in
            (try CollectionService.fetchCopies(db), try Copy.fetchAll(db))
        }
        #expect(fast.count == 13)
        #expect(fast.sorted { $0.id.uuidString < $1.id.uuidString } == record.sorted { $0.id.uuidString < $1.id.uuidString })
    }

    @Test func aCopyRowWithAnImpossibleTimestampFailsTheSnapshot() async throws {
        try await fixture.user.writer.write { db in
            try db.execute(sql: """
                INSERT INTO copies (id, game, name, finish, inserted_at, updated_at)
                VALUES ('00000000-0000-4000-8000-0000000000aa', 'mtg', 'Odd', 'nonfoil', '2026-13-01T00:00:00Z', '2026-12-01T00:00:00Z')
                """)
        }
        await #expect(throws: CopyRowError.self) { try await service.snapshot(CollectionQuery()) }
    }

    // The fixture's addOverlay calls notifyChanges(in:) itself, as the WITHOUT ROWID overlay
    // table needs; CatalogRefresherTests covers the refresher's own call.
    @Test(.timeLimit(.minutes(1))) func changesFireAfterACommitToCopiesAndToTheOverlay() async throws {
        var changes = service.changes().makeAsyncIterator()
        try await fixture.insert([makeCopy(copyID(1))])
        #expect(await changes.next() != nil)
        try await fixture.addOverlay(
            CollectionCatalogFixture.allPrices, fetchedAt: "2026-12-01T00:00:00Z", usd: "2.00", usdFoil: nil, usdEtched: nil)
        #expect(await changes.next() != nil)
        try await fixture.user.writer.write { db in
            try db.execute(sql: "DELETE FROM copies")
        }
        #expect(await changes.next() != nil)
    }
}
