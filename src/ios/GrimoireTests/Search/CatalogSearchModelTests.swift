// The Search tab's model (change add-ios-catalog-and-collection, task 10.1, Decisions 3, 4, and
// 18, and the Event Table): typing settles 300 ms after the last change and then searches once;
// each settled result records one catalog_search with the text's length and never the text; a
// result for earlier text is dropped; filters count into filter_count; with no text and no
// filter the screen shows the recently viewed cards. The debounce's sleep is injected.
import Foundation
import GrimoireCollection
import GrimoireData
import GrimoireEvents
import Synchronization
import Testing

@testable import Grimoire

/// Counts the model's searches and, once `hold()` is called, keeps each new search waiting
/// until `release()`.
final class SearchProbe: Sendable {
    private struct State {
        var texts: [String] = []
        var holding = false
        var held: [CheckedContinuation<Void, Never>] = []
    }

    private let state = Mutex(State())
    let search: CatalogSearch

    init(_ search: CatalogSearch) { self.search = search }

    var texts: [String] { state.withLock { $0.texts } }
    var heldCount: Int { state.withLock { $0.held.count } }

    func hold() { state.withLock { $0.holding = true } }

    func release() {
        let held = state.withLock { state in
            state.holding = false
            defer { state.held = [] }
            return state.held
        }
        for continuation in held { continuation.resume() }
    }

    var function: CatalogSearchModel.Search {
        { [self] text, filters, offset in
            state.withLock { $0.texts.append(text) }
            await withCheckedContinuation { continuation in
                let wait = state.withLock { state -> Bool in
                    guard state.holding else { return false }
                    state.held.append(continuation)
                    return true
                }
                if !wait { continuation.resume() }
            }
            return try await search.search(text: text, filters: filters, offset: offset)
        }
    }
}

@MainActor
struct CatalogSearchModelTests {
    let fixture: SearchModelFixture
    let appModel: AppModel
    let sleeper = ManualSleeper()
    let probe: SearchProbe
    let model: CatalogSearchModel

    init() throws {
        fixture = try SearchModelFixture()
        appModel = try fixture.appModel()
        probe = SearchProbe(try #require(appModel.catalogSearch))
        model = CatalogSearchModel(appModel: appModel, sleep: sleeper.sleep, search: probe.function)
    }

    private func type(_ text: String) {
        for count in 1...text.count {
            model.updateText(String(text.prefix(count)))
        }
    }

    @Test func typingSettlesAfter300MillisecondsAndSearchesOnce() async throws {
        type("ember")
        try await waitUntil { sleeper.pending.count == 1 }
        #expect(sleeper.pending == [.milliseconds(300)])
        #expect(probe.texts.isEmpty)

        sleeper.resumeAll()
        try await waitUntil { model.phase == .results }
        #expect(probe.texts == ["ember"])
        #expect(model.rows.map(\.name) == ["Ember Spark"])
        #expect(model.rows.first?.printCount == 3)
        #expect(sleeper.pending.isEmpty)
    }

    @Test func eachSettledResultRecordsOneCatalogSearchWithItsLengthAndNoText() async throws {
        type("  frost ")
        try await waitUntil { sleeper.pending.count == 1 }
        sleeper.resumeAll()
        try await waitUntil { model.phase == .results }
        // A space more settles on the same search: nothing new is searched or recorded.
        model.updateText("  frost  ")
        try await Task.sleep(for: .milliseconds(50))
        #expect(sleeper.pending.isEmpty)
        type("zzzz")
        try await waitUntil { sleeper.pending.count == 1 }
        sleeper.resumeAll()
        try await waitUntil { model.phase == .noResults }

        let events = try await fixture.events(named: "catalog_search")
        #expect(events.count == 2)
        #expect(probe.texts == ["frost", "zzzz"])
        let first = try #require(events.first)
        #expect(Set(first.keys) == ["surface", "result_count", "query_length", "filter_count", "substring_matches", "duration_ms"])
        #expect(first["surface"] as? String == "search")
        #expect(first["result_count"] as? Int == 1)
        #expect(first["query_length"] as? Int == 5)
        #expect(first["filter_count"] as? Int == 0)
        #expect(first["substring_matches"] as? Int == 0)
        #expect((first["duration_ms"] as? Int).map { $0 >= 0 } == true)
        #expect(events[1]["result_count"] as? Int == 0)
        #expect(events[1]["query_length"] as? Int == 4)
        for event in events {
            for value in event.values {
                #expect((value as? String).map { !$0.contains("frost") && !$0.contains("zzzz") } ?? true)
            }
        }
    }

    @Test func aResultForEarlierTextIsDropped() async throws {
        probe.hold()
        type("ember")
        try await waitUntil { sleeper.pending.count == 1 }
        sleeper.resumeAll()
        try await waitUntil { probe.heldCount == 1 }

        type("frost")
        try await waitUntil { sleeper.pending.count == 1 }
        sleeper.resumeAll()
        try await waitUntil { probe.heldCount == 2 }
        probe.release()

        try await waitUntil { model.rows.map(\.name) == ["Frost Shard"] }
        // Give the earlier search time to answer; it changes nothing.
        try await Task.sleep(for: .milliseconds(200))
        #expect(model.rows.map(\.name) == ["Frost Shard"])
        let events = try await fixture.events(named: "catalog_search")
        #expect(events.count == 1)
        #expect(events.first?["query_length"] as? Int == 5)
    }

    @Test func filtersCountIntoFilterCount() async throws {
        model.updateFilters(CatalogSearchFilters(setCode: "tsa", rarities: ["common"], colors: ["R"]))
        try await waitUntil { sleeper.pending.count == 1 }
        sleeper.resumeAll()
        try await waitUntil { model.phase == .results }
        // No text and three filters: the filtered cards in name order.
        #expect(model.rows.map(\.name) == ["Ember Spark"])
        let events = try await fixture.events(named: "catalog_search")
        #expect(events.count == 1)
        #expect(events.first?["filter_count"] as? Int == 3)
        #expect(events.first?["query_length"] as? Int == 0)
    }

    @Test func idleShowsTheRecentlyViewedCardsNewestFirst() async throws {
        let user = try #require(appModel.userDatabase)
        let views = RecentCardViews(user: user)
        try await views.recordView(oracleID: SearchModelFixture.frostOracle)
        try await views.recordView(oracleID: SearchModelFixture.emberOracle)

        await model.appear()
        #expect(model.phase == .idle)
        #expect(model.recent.map(\.name) == ["Ember Spark", "Frost Shard"])
        #expect(model.recent.map(\.printCount) == [3, 1])
        // One code point is still idle, and searches nothing.
        model.updateText("e")
        #expect(model.phase == .idle)
        #expect(sleeper.pending.isEmpty)
        #expect(try await fixture.events(named: "catalog_search").isEmpty)
    }

    @Test func ownedCountsShowNothingUntilKnownThenTheCount() async throws {
        let collection = try #require(appModel.collection)
        _ = try await collection.add(AddCopiesRequest(identity: .print(SearchModelFixture.frost), source: .search))
        type("frost")
        #expect(model.ownedText(for: SearchModelFixture.frostOracle) == nil)
        try await waitUntil { sleeper.pending.count == 1 }
        sleeper.resumeAll()
        try await waitUntil { model.ownedText(for: SearchModelFixture.frostOracle) != nil }
        #expect(model.ownedText(for: SearchModelFixture.frostOracle) == "Owned: 1")
        type("ember")
        try await waitUntil { sleeper.pending.count == 1 }
        sleeper.resumeAll()
        try await waitUntil { model.ownedText(for: SearchModelFixture.emberOracle) != nil }
        #expect(model.ownedText(for: SearchModelFixture.emberOracle) == "Not Owned")
    }

    @Test func textIsCappedAt200CodePoints() {
        model.updateText(String(repeating: "é", count: 250))
        #expect(model.text.unicodeScalars.count == 200)
    }

    @Test func withoutACatalogTheTabSaysTheCatalogCouldNotBeOpened() throws {
        let appModel = AppModel(
            catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { try Fixture.eventLog() },
            refreshTransport: StubTransport(), networkStatus: TestNetworkStatus(available: false),
            imageDirectory: try ScratchFolder().url)
        let model = CatalogSearchModel(appModel: appModel, sleep: sleeper.sleep)
        #expect(model.phase == .catalogUnavailable)
        model.updateText("ember")
        #expect(model.phase == .catalogUnavailable)
        #expect(sleeper.pending.isEmpty)
    }
}
