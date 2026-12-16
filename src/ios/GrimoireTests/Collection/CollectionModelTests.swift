// The Collection tab's model (change add-ios-catalog-and-collection, task 11.1, Decisions 11,
// 12, and 18, and the Event Table): the value caption for no, one, and several unpriced groups
// and for no priced group; the search status; one collection_view_changed for each sort or
// filter change and for each settled search, and none on the first load; and the snapshot
// rebuilt after `changes()`, debounced 100 ms. The debounces' sleep is injected.
import Foundation
import GRDB
import GrimoireCollection
import GrimoireData
import GrimoireEvents
import Synchronization
import Testing

@testable import Grimoire

@MainActor
struct CollectionModelTests {
    let fixture: SearchModelFixture
    let appModel: AppModel
    let collection: CollectionService
    let sleeper = ManualSleeper()
    let model: CollectionModel

    init() throws {
        fixture = try SearchModelFixture()
        appModel = try fixture.appModel()
        collection = try #require(appModel.collection)
        model = CollectionModel(appModel: appModel, sleep: sleeper.sleep, timeZone: TimeZone(identifier: "UTC")!)
    }

    private func add(_ printID: UUID, count: Int = 1, condition: GrimoireData.Condition = .nearMint) async throws {
        _ = try await collection.add(AddCopiesRequest(
            identity: .print(printID), condition: condition, count: count, source: .search))
    }

    private func loaded() async throws {
        await model.load()
        #expect(model.phase == .ready)
    }

    // MARK: Value caption

    @Test func theValueCaptionDropsItsFirstSentenceWhenEveryGroupIsPriced() async throws {
        try await add(SearchModelFixture.emberNew, count: 2)
        try await add(SearchModelFixture.frost)
        try await loaded()
        #expect(model.valueText == "$2,469.38")
        #expect(model.valueCaption == "Prices as of Nov 27, 2026.")
        #expect(model.copiesText == "3")
        #expect(model.uniqueCardsText == "2")
    }

    @Test func theValueCaptionCountsOneUnpricedGroupInTheSingular() async throws {
        try await add(SearchModelFixture.frost)
        try await add(SearchModelFixture.emberNoPrice)
        try await loaded()
        #expect(model.valueCaption == "1 group has no price. Prices as of Nov 27, 2026.")
    }

    @Test func theValueCaptionCountsSeveralUnpricedGroups() async throws {
        try await add(SearchModelFixture.frost)
        try await add(SearchModelFixture.emberNoPrice)
        try await add(SearchModelFixture.emberEUR)
        try await add(SearchModelFixture.emberEUR, condition: .damaged)
        try await loaded()
        #expect(model.valueCaption == "3 groups have no price. Prices as of Nov 27, 2026.")
    }

    @Test func theValueCaptionSaysSoWhenNoGroupIsPriced() async throws {
        try await add(SearchModelFixture.emberNoPrice)
        try await loaded()
        #expect(model.valueText == "$0.00")
        #expect(model.valueCaption == "No group has a price yet.")
    }

    @Test func anEmptyCollectionIsEmpty() async throws {
        try await loaded()
        #expect(model.isEmpty)
        #expect(model.groups.isEmpty)
    }

    // MARK: Search

    @Test func aRowsCopiesReadAsWords() {
        #expect(CollectionModel.copiesLabel(1) == "1 copy")
        #expect(CollectionModel.copiesLabel(2) == "2 copies")
        #expect(CollectionModel.copiesLabel(1_200) == "1,200 copies")
    }

    @Test func leadingSpaceDoesNotCountTowardThe200CodePoints() async throws {
        let letters = String(repeating: "a", count: 200)
        model.updateText(" \u{3000}\t" + letters + "b")
        #expect(model.text == letters)
    }

    @Test func theSearchStatusSaysHowManyOfAllGroupsMatch() async throws {
        try await add(SearchModelFixture.emberNew)
        try await add(SearchModelFixture.frost)
        try await loaded()
        #expect(model.searchStatus == nil)

        model.updateText("  ember ")
        try await waitUntil { sleeper.pending == [.milliseconds(300)] }
        #expect(model.groups.count == 2)
        sleeper.resumeAll()
        try await waitUntil { model.groups.count == 1 }
        #expect(model.searchStatus == "1 of 2 groups match “ember”.")
        // The tiles still describe the whole collection.
        #expect(model.uniqueCardsText == "2")

        model.updateText("zz")
        try await waitUntil { sleeper.pending.count == 1 }
        sleeper.resumeAll()
        try await waitUntil { model.groups.isEmpty }
        #expect(model.isEmpty == false)
        #expect(model.noMatchSentence == "No groups match “zz”.")

        model.clearSearch()
        try await waitUntil { model.groups.count == 2 }
        #expect(model.text.isEmpty)
        #expect(model.searchStatus == nil)
    }

    // MARK: Events

    @Test func theFirstLoadRecordsNothing() async throws {
        try await add(SearchModelFixture.emberNew)
        try await loaded()
        await model.load()
        #expect(try await fixture.events(named: "collection_view_changed").isEmpty)
    }

    @Test func eachSortAndFilterChangeRecordsOneCollectionViewChanged() async throws {
        try await add(SearchModelFixture.emberNew)
        try await add(SearchModelFixture.frost)
        try await add(SearchModelFixture.emberNoPrice)
        try await loaded()

        await model.setSort(.value)
        await model.setSort(.value)                 // the same sort again: no change
        await model.setPriceFilter(.noPrice)
        await model.setFinishFilter(.nonfoil)
        #expect(model.groups.map(\.catalogPrintID) == [SearchModelFixture.emberNoPrice])
        #expect(model.filterCount == 2)
        await model.clearFilters()

        let events = try await fixture.events(named: "collection_view_changed")
        #expect(events.count == 4)
        let first = try #require(events.first)
        #expect(Set(first.keys) == ["sort", "filter_count", "searching", "group_count"])
        #expect(first["sort"] as? String == "value")
        #expect(first["filter_count"] as? Int == 0)
        #expect(first["searching"] as? Bool == false)
        #expect(first["group_count"] as? Int == 3)
        #expect(events[1]["filter_count"] as? Int == 1)
        #expect(events[1]["group_count"] as? Int == 1)
        #expect(events[2]["filter_count"] as? Int == 2)
        #expect(events[3]["filter_count"] as? Int == 0)
        #expect(events[3]["group_count"] as? Int == 3)
    }

    @Test func aSearchRecordsOneCollectionViewChangedWhenItSettles() async throws {
        try await add(SearchModelFixture.emberNew)
        try await add(SearchModelFixture.frost)
        try await loaded()

        for count in 1...5 { model.updateText(String("ember".prefix(count))) }
        try await waitUntil { sleeper.pending.count == 1 }
        #expect(try await fixture.events(named: "collection_view_changed").isEmpty)
        sleeper.resumeAll()
        try await waitUntil { model.groups.count == 1 }
        // A trailing space settles on the same search: nothing is recorded.
        model.updateText("ember ")
        try await waitUntil { sleeper.pending.count == 1 }
        sleeper.resumeAll()
        try await Task.sleep(for: .milliseconds(100))

        let events = try await fixture.events(named: "collection_view_changed")
        #expect(events.count == 1)
        #expect(events.first?["searching"] as? Bool == true)
        #expect(events.first?["group_count"] as? Int == 1)
        #expect(events.first?["sort"] as? String == "name")
        for event in events {
            for value in event.values { #expect((value as? String).map { !$0.contains("ember") } ?? true) }
        }
    }

    // MARK: Changes

    @Test func theSnapshotRefreshesAfterChangesDebounced100Milliseconds() async throws {
        try await add(SearchModelFixture.emberNew)
        try await loaded()
        let observing = Task { await model.observeChanges() }
        defer { observing.cancel() }
        // Let the observation start before the commit.
        try await Task.sleep(for: .milliseconds(100))

        try await add(SearchModelFixture.frost)
        try await waitUntil { sleeper.pending == [.milliseconds(100)] }
        #expect(model.groups.count == 1)
        sleeper.resumeAll()
        try await waitUntil { model.groups.count == 2 }
        #expect(model.copiesText == "2")
        #expect(try await fixture.events(named: "collection_view_changed").isEmpty)
    }

    @Test func aBurstOfChangesRebuildsOnce() async throws {
        try await loaded()
        let counter = SnapshotCounter()
        let counted = CollectionModel(
            appModel: appModel, sleep: sleeper.sleep, timeZone: TimeZone(identifier: "UTC")!,
            snapshot: counter.wrap(collection))
        await counted.load()
        let observing = Task { await counted.observeChanges() }
        defer { observing.cancel() }
        try await Task.sleep(for: .milliseconds(100))

        try await add(SearchModelFixture.frost)
        try await waitUntil { sleeper.pending.count == 1 }
        try await add(SearchModelFixture.emberNew)
        // The second change restarts the wait: still one sleep pending.
        try await Task.sleep(for: .milliseconds(100))
        #expect(sleeper.pending.count == 1)
        sleeper.resumeAll()
        try await waitUntil { counted.groups.count == 2 }
        #expect(counter.count == 2)                // the first load and one rebuild
    }

    @Test func aFailedSnapshotShowsTheErrorAndTryAgainLoads() async throws {
        try await add(SearchModelFixture.frost)
        let failing = Mutex(true)
        let collection = collection
        let model = CollectionModel(
            appModel: appModel, sleep: sleeper.sleep, timeZone: TimeZone(identifier: "UTC")!,
            snapshot: { query in
                if failing.withLock({ $0 }) { throw Fixture.Failure() }
                return try await collection.snapshot(query)
            })
        await model.load()
        #expect(model.phase == .failed)
        #expect(model.errorDetails?.isEmpty == false)

        failing.withLock { $0 = false }
        await model.tryAgain()
        #expect(model.phase == .ready)
        #expect(model.errorDetails == nil)
        #expect(model.groups.count == 1)
        #expect(try await fixture.events(named: "collection_view_changed").isEmpty)
    }

    /// A sort change whose answer comes after a later filter change's still records, from its
    /// own answer, and leaves the later change's snapshot shown.
    @Test func aChangeAnsweredAfterANewerOneStillRecordsItsOwnEvent() async throws {
        try await add(SearchModelFixture.emberNew)
        try await add(SearchModelFixture.frost)
        try await add(SearchModelFixture.emberNoPrice)
        let held = HeldSnapshot(collection)
        let model = CollectionModel(
            appModel: appModel, sleep: sleeper.sleep, timeZone: TimeZone(identifier: "UTC")!, snapshot: held.function)
        await model.load()

        held.holdNext()
        let sorting = Task { await model.setSort(.value) }
        try await waitUntil { held.heldCount == 1 }
        await model.setPriceFilter(.noPrice)
        held.release()
        await sorting.value

        #expect(model.groups.map(\.catalogPrintID) == [SearchModelFixture.emberNoPrice])
        let events = try await fixture.events(named: "collection_view_changed")
        #expect(events.count == 2)
        let sortEvent = try #require(events.first { $0["filter_count"] as? Int == 0 })
        #expect(sortEvent["sort"] as? String == "value")
        #expect(sortEvent["group_count"] as? Int == 3)
        let filterEvent = try #require(events.first { $0["filter_count"] as? Int == 1 })
        #expect(filterEvent["group_count"] as? Int == 1)
    }

    @Test func theUnknownFinishFilterFollowsTheCollection() async throws {
        let user = try #require(appModel.userDatabase)
        let date = Date(timeIntervalSince1970: 1_796_724_900)
        let copy = Copy(
            id: UUID(), name: "Ember Spark", setCode: "tsb", collectorNumber: "7",
            catalogPrintID: SearchModelFixture.emberNew, finish: .unknown, notes: nil, insertedAt: date, updatedAt: date)
        try await user.writer.write { db in try copy.insert(db) }
        try await loaded()
        #expect(model.hasUnknownFinish)

        try await collection.deleteCopy(copyID: copy.id)
        await model.load()
        #expect(model.hasUnknownFinish == false)
    }
}

/// The collection's snapshot; after `holdNext()`, the next read waits until `release()`.
final class HeldSnapshot: Sendable {
    private struct State {
        var holdNext = false
        var held: [CheckedContinuation<Void, Never>] = []
    }

    private let state = Mutex(State())
    private let collection: CollectionService

    init(_ collection: CollectionService) { self.collection = collection }

    var heldCount: Int { state.withLock { $0.held.count } }

    func holdNext() { state.withLock { $0.holdNext = true } }

    func release() {
        let held = state.withLock { state in
            defer { state.held = [] }
            return state.held
        }
        for continuation in held { continuation.resume() }
    }

    var function: CollectionModel.Snapshot {
        { [self] query in
            await withCheckedContinuation { continuation in
                let wait = state.withLock { state -> Bool in
                    guard state.holdNext else { return false }
                    state.holdNext = false
                    state.held.append(continuation)
                    return true
                }
                if !wait { continuation.resume() }
            }
            return try await collection.snapshot(query)
        }
    }
}

/// Counts the model's snapshot reads.
final class SnapshotCounter: Sendable {
    private let state = Mutex(0)

    var count: Int { state.withLock { $0 } }

    func wrap(_ collection: CollectionService) -> CollectionModel.Snapshot {
        { [self] query in
            state.withLock { $0 += 1 }
            return try await collection.snapshot(query)
        }
    }
}
