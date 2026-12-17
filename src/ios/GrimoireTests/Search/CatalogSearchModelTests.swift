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

/// Wraps the collection's owned count lookup and, once `hold()` is called, keeps each new
/// lookup waiting until `release()`.
final class OwnedCountProbe: Sendable {
    private struct State {
        var holding = false
        var held: [CheckedContinuation<Void, Never>] = []
    }

    private let state = Mutex(State())
    let collection: CollectionService

    init(_ collection: CollectionService) { self.collection = collection }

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

    var function: @Sendable ([UUID]) async throws -> [UUID: OwnedCount] {
        { [self] ids in
            await withCheckedContinuation { continuation in
                let wait = state.withLock { state -> Bool in
                    guard state.holding else { return false }
                    state.held.append(continuation)
                    return true
                }
                if !wait { continuation.resume() }
            }
            return try await collection.ownedCounts(oracleIDs: ids)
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
        #expect(model.rows.first?.printCount == 4)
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

    @Test func aFilterOnlySearchWithNoMatchSaysTheFiltersMatchNothing() async throws {
        model.updateFilters(CatalogSearchFilters(setCode: "emx"))     // a set with no cards
        try await waitUntil { sleeper.pending.count == 1 }
        sleeper.resumeAll()
        try await waitUntil { model.phase == .noResults }
        #expect(model.shownText == "")
        #expect(CatalogSearchModel.noResultsSentence(model.shownText) == "No cards match these filters.")
        #expect(CatalogSearchModel.noResultsSentence("zzz") == "Nothing matches “zzz”. Check the spelling or clear the filters.")
    }

    @Test func idleShowsTheRecentlyViewedCardsNewestFirst() async throws {
        let user = try #require(appModel.userDatabase)
        let views = RecentCardViews(user: user)
        try await views.recordView(oracleID: SearchModelFixture.frostOracle)
        try await views.recordView(oracleID: SearchModelFixture.emberOracle)

        #expect(model.symbolTable == .empty)
        await model.appear()
        #expect(model.phase == .idle)
        #expect(model.recent.map(\.name) == ["Ember Spark", "Frost Shard"])
        // The symbol table for the rows' mana costs, read once on appear.
        #expect(model.symbolTable.symbol("{R}")?.english == "one red mana")
        #expect(model.recent.map(\.printCount) == [4, 1])
        // One code point is still idle, and searches nothing.
        model.updateText("e")
        #expect(model.phase == .idle)
        #expect(sleeper.pending.isEmpty)
        #expect(try await fixture.events(named: "catalog_search").isEmpty)
    }

    @Test func ownedCountsShowNothingUntilKnownThenTheCount() async throws {
        let collection = try #require(appModel.collection)
        _ = try await collection.add(AddCopiesRequest(identity: .print(SearchModelFixture.frost), source: .search))
        let lookup = OwnedCountProbe(collection)
        lookup.hold()
        let model = CatalogSearchModel(
            appModel: appModel, sleep: sleeper.sleep, search: probe.function, ownedCounts: lookup.function)
        for count in 1...5 { model.updateText(String("frost".prefix(count))) }
        try await waitUntil { sleeper.pending.count == 1 }
        sleeper.resumeAll()
        try await waitUntil { lookup.heldCount == 1 }
        // The row shows while the index has not answered, with no count.
        #expect(model.rows.map(\.name) == ["Frost Shard"])
        #expect(model.ownedText(for: SearchModelFixture.frostOracle) == nil)
        lookup.release()
        try await waitUntil { model.ownedText(for: SearchModelFixture.frostOracle) != nil }
        #expect(model.ownedText(for: SearchModelFixture.frostOracle) == "Owned: 1")
        for count in 1...5 { model.updateText(String("ember".prefix(count))) }
        try await waitUntil { sleeper.pending.count == 1 }
        sleeper.resumeAll()
        try await waitUntil { model.ownedText(for: SearchModelFixture.emberOracle) != nil }
        #expect(model.ownedText(for: SearchModelFixture.emberOracle) == "Not Owned")
    }

    @Test func retypingTheTextOfASearchStillRunningKeepsItsAnswer() async throws {
        probe.hold()
        type("ember")
        try await waitUntil { sleeper.pending.count == 1 }
        sleeper.resumeAll()
        try await waitUntil { probe.heldCount == 1 }
        // A trailing space while the search runs settles on the same query.
        model.updateText("ember ")
        try await Task.sleep(for: .milliseconds(50))
        sleeper.resumeAll()
        probe.release()
        try await waitUntil { model.phase == .results }
        #expect(model.rows.map(\.name) == ["Ember Spark"])
        #expect(probe.texts == ["ember"])
        #expect(try await fixture.events(named: "catalog_search").count == 1)
    }

    @Test func returningToTheShownTextDropsAnAnswerForOtherText() async throws {
        type("ember")
        try await waitUntil { sleeper.pending.count == 1 }
        sleeper.resumeAll()
        try await waitUntil { model.phase == .results }
        probe.hold()
        model.updateText("frost")
        try await waitUntil { sleeper.pending.count == 1 }
        sleeper.resumeAll()
        try await waitUntil { probe.heldCount == 1 }
        model.updateText("ember")
        probe.release()
        try await Task.sleep(for: .milliseconds(200))
        #expect(model.rows.map(\.name) == ["Ember Spark"])
        #expect(model.phase == .results)
    }

    @Test func textIsCappedAt200CodePoints() {
        model.updateText(String(repeating: "é", count: 250))
        #expect(model.text.unicodeScalars.count == 200)
    }

    @Test func withoutACatalogTheTabSaysTheCatalogCouldNotBeOpened() throws {
        let appModel = try Fixture.appModel(
            catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { try Fixture.eventLog() })
        let model = CatalogSearchModel(appModel: appModel, sleep: sleeper.sleep)
        #expect(model.phase == .catalogUnavailable)
        model.updateText("ember")
        #expect(model.phase == .catalogUnavailable)
        #expect(sleeper.pending.isEmpty)
    }
}
