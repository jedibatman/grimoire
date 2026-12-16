// The catalog search performance gate (change add-ios-catalog-and-collection, Global
// Constraints, Performance): a two-token prefix search's first page over the bundled
// catalog, which the host app of this test target carries, in under 500 ms on the simulator.
// `li bo` is the first search after the catalog opens; `of th` matches over a thousand
// cards, so its first page is full. Browsing by Rarity = common alone, with no text, holds
// its first page and a later one to the same gate.
import Foundation
import GrimoireData
import Testing

struct SearchPerformanceTests {
    @Test func aTwoTokenSearchsFirstPageIsUnderTheSimulatorGate() async throws {
        let search = CatalogSearch(catalog: try CatalogStore.bundled())
        let clock = ContinuousClock()

        var start = clock.now
        let lightning = try await search.search(text: "li bo", filters: CatalogSearchFilters())
        let firstElapsed = start.duration(to: clock.now)

        start = clock.now
        let broad = try await search.search(text: "of th", filters: CatalogSearchFilters())
        let broadElapsed = start.duration(to: clock.now)

        print("SearchPerformanceTests: li bo \(firstElapsed), of th \(broadElapsed)")
        #expect(lightning.rows.contains { $0.name == "Lightning Bolt" })
        #expect(broad.rows.count == 50)
        #expect(broad.hasMore)
        #expect(firstElapsed < .milliseconds(500))
        #expect(broadElapsed < .milliseconds(500))
    }

    @Test func browsingByRarityAloneIsUnderTheSimulatorGate() async throws {
        let search = CatalogSearch(catalog: try CatalogStore.bundled())
        let filters = CatalogSearchFilters(rarities: ["common"])
        let clock = ContinuousClock()

        var start = clock.now
        let first = try await search.search(text: "", filters: filters)
        let firstElapsed = start.duration(to: clock.now)

        start = clock.now
        let later = try await search.search(text: "", filters: filters, offset: 500)
        let laterElapsed = start.duration(to: clock.now)

        print("SearchPerformanceTests: common, first page \(firstElapsed), offset 500 \(laterElapsed)")
        #expect(first.rows.count == 50 && first.hasMore)
        #expect(later.rows.count == 50 && later.hasMore)
        #expect(Set(first.rows.map(\.id)).isDisjoint(with: later.rows.map(\.id)))
        #expect(firstElapsed < .milliseconds(500))
        #expect(laterElapsed < .milliseconds(500))
    }
}
