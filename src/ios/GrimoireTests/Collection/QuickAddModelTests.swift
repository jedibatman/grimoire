// Quick Add's model (change add-ios-catalog-and-collection, task 11.3, Decisions 3, 14, 16,
// and 18, and the spec's "Phone Quick Add" and "Phone Exact Add Undo"): the search starts at 2
// code points, 250 ms after the last keystroke, asking for at most 8 cards in the Set setting,
// and a set-and-number text finds that print; Return adds the first option with the settings
// and asks the field to select its text; Return while the current text's results are pending
// waits for them and never adds an earlier text's option; Foil on a print without foil adds
// nothing and says so; the log is newest first with "Now {n} owned"; Undo marks its row; no
// toast is raised; the settings outlive the model; and the events carry source `quick_add`.
// The debounce's sleep, the name search, and the owned count lookup are injected.
import Foundation
import GrimoireCollection
import GrimoireData
import GrimoireEvents
import Synchronization
import Testing

@testable import Grimoire

/// Wraps the catalog's name search, records each call's text, set, and limit, and, once
/// `hold()` is called, keeps each new search waiting until `release()`. After `failNext()`,
/// the next search throws.
final class QuickAddSearchProbe: Sendable {
    private struct State {
        var calls: [(text: String, setCode: String?, limit: Int)] = []
        var holding = false
        var held: [CheckedContinuation<Void, Never>] = []
        var failNext = false
    }

    struct Failure: Error {}

    private let state = Mutex(State())
    let search: CatalogSearch

    init(_ search: CatalogSearch) { self.search = search }

    var texts: [String] { state.withLock { $0.calls.map(\.text) } }
    var setCodes: [String?] { state.withLock { $0.calls.map(\.setCode) } }
    var limits: [Int] { state.withLock { $0.calls.map(\.limit) } }
    var heldCount: Int { state.withLock { $0.held.count } }

    func hold() { state.withLock { $0.holding = true } }
    func failNext() { state.withLock { $0.failNext = true } }

    func release() {
        let held = state.withLock { state in
            state.holding = false
            defer { state.held = [] }
            return state.held
        }
        for continuation in held { continuation.resume() }
    }

    var function: QuickAddModel.NameSearch {
        { [self] text, filters, limit in
            state.withLock { $0.calls.append((text, filters.setCode, limit)) }
            await withCheckedContinuation { continuation in
                let wait = state.withLock { state -> Bool in
                    guard state.holding else { return false }
                    state.held.append(continuation)
                    return true
                }
                if !wait { continuation.resume() }
            }
            let fail = state.withLock { state in
                defer { state.failNext = false }
                return state.failNext
            }
            if fail { throw Failure() }
            return try await search.search(text: text, filters: filters, limit: limit)
        }
    }
}

@MainActor
struct QuickAddModelTests {
    let fixture: SearchModelFixture
    let appModel: AppModel
    let collection: CollectionService
    let user: UserDatabase
    let sleeper = ManualSleeper()
    let probe: QuickAddSearchProbe
    let defaults: UserDefaults

    init() throws {
        fixture = try SearchModelFixture()
        appModel = try fixture.appModel()
        collection = try #require(appModel.collection)
        user = try #require(appModel.userDatabase)
        probe = QuickAddSearchProbe(try #require(appModel.catalogSearch))
        defaults = try #require(UserDefaults(suiteName: "quick-add-tests-\(UUID().uuidString)"))
    }

    private func makeModel(ownedCounts: CatalogSearchModel.OwnedCounts? = nil) -> QuickAddModel {
        QuickAddModel(
            appModel: appModel, defaults: defaults, sleep: sleeper.sleep, search: probe.function, ownedCounts: ownedCounts)
    }

    private func type(_ model: QuickAddModel, _ text: String) {
        for count in 1...text.count { model.updateText(String(text.prefix(count))) }
    }

    /// Types `text` and lets its search settle.
    private func settle(_ model: QuickAddModel, _ text: String) async throws {
        type(model, text)
        try await waitUntil { sleeper.pending.count == 1 }
        sleeper.resumeAll()
        try await waitUntil { model.shownText == text.trimmingCharacters(in: .whitespaces) }
    }

    // MARK: Search

    @Test func theSearchStartsAt2CodePointsAfter250MillisecondsWithAtMost8OptionsInTheSet() async throws {
        let model = makeModel()
        model.setSetCode("tsa")
        model.updateText("e")
        try await Task.sleep(for: .milliseconds(50))
        #expect(sleeper.pending.isEmpty)

        model.updateText("em")
        try await waitUntil { sleeper.pending.count == 1 }
        #expect(sleeper.pending == [.milliseconds(250)])
        #expect(probe.texts.isEmpty)
        sleeper.resumeAll()
        try await waitUntil { !model.options.isEmpty }
        #expect(probe.texts == ["em"])
        #expect(probe.limits == [8])
        #expect(probe.setCodes == ["tsa"])
        let option = try #require(model.options.first)
        #expect(option.print.base.setCode == "tsa")
        #expect(option.title == "Ember Spark · TSA #146")
        #expect(option.printCountText == "(4 prints)")
        #expect(model.options.count <= 8)

        let events = try await fixture.events(named: "catalog_search")
        #expect(events.count == 1)
        #expect(events.first?["surface"] as? String == "quick_add")
        #expect(events.first?["query_length"] as? Int == 2)
        #expect(events.first?["filter_count"] as? Int == 1)
    }

    @Test func aSetAndNumberTextFindsThatPrint() async throws {
        let model = makeModel()
        try await settle(model, "tsa 20")
        let option = try #require(model.options.first)
        #expect(option.print.id == SearchModelFixture.frost)
        #expect(option.title == "Frost Shard · TSA #20")
        #expect(option.printCountText == nil)
    }

    @Test func ownedCountsOnTheOptionsAreNilUntilTheIndexLoads() async throws {
        let owned = OwnedCountProbe(collection)
        owned.hold()
        let model = makeModel(ownedCounts: owned.function)
        try await settle(model, "frost")
        let option = try #require(model.options.first)
        try await waitUntil { owned.heldCount == 1 }
        #expect(model.ownedText(for: option) == nil)
        owned.release()
        try await waitUntil { model.ownedText(for: option) != nil }
        #expect(model.ownedText(for: option) == "Not Owned")
    }

    @Test func aSearchWithNoOptionsSaysNoCardsMatch() async throws {
        let model = makeModel()
        #expect(model.statusText == nil)
        try await settle(model, "zzqx ")
        #expect(model.options.isEmpty)
        #expect(model.statusText == "No cards match “zzqx”.")
        // New text drops the sentence until its own search answers.
        model.updateText("zzqxy")
        #expect(model.statusText == nil)
    }

    @Test func ownedCountsFollowCommitsWhileTheSheetIsShown() async throws {
        let model = makeModel()
        let observing = Task { await model.observeChanges() }
        defer { observing.cancel() }
        try await settle(model, "frost")
        let option = try #require(model.options.first)
        try await waitUntil { model.ownedText(for: option) != nil }
        #expect(model.ownedText(for: option) == "Not Owned")

        // An add outside Quick Add, as the Full Form makes.
        _ = try await collection.add(AddCopiesRequest(identity: .print(SearchModelFixture.frost), source: .search))
        try await waitUntil { model.ownedText(for: option) == "Owned: 1" }
        #expect(model.ownedText(for: option) == "Owned: 1")
    }

    @Test func aCountThatAnswersLateDoesNotReplaceANewerOne() async throws {
        let held = HeldFirstRead()
        let collection = collection
        let model = makeModel(ownedCounts: { ids in
            let counts = try await collection.ownedCounts(oracleIDs: ids)
            await held.pass()
            return counts
        })
        let observing = Task { await model.observeChanges() }
        defer { observing.cancel() }
        try await Task.sleep(for: .milliseconds(100))         // let the observation start
        // The search's read counts no copies, then waits.
        try await settle(model, "frost")
        let option = try #require(model.options.first)
        try await waitUntil { held.calls == 1 }
        // A commit's reread counts one copy and answers first.
        _ = try await collection.add(AddCopiesRequest(identity: .print(SearchModelFixture.frost), source: .search))
        try await waitUntil { model.ownedText(for: option) == "Owned: 1" }
        held.release()
        try await Task.sleep(for: .milliseconds(200))
        #expect(model.ownedText(for: option) == "Owned: 1")
    }

    @Test func aFailedSearchSaysSoAndReturnTriesItAgain() async throws {
        let model = makeModel()
        probe.failNext()
        try await settle(model, "frost")
        try await waitUntil { model.statusText != nil }
        #expect(model.statusText == "The card search failed. Press Return to try again.")
        #expect(model.options.isEmpty)

        await model.submit()?.value
        #expect(probe.texts == ["frost", "frost"])
        #expect(model.statusText == nil)
        #expect(model.options.first?.print.id == SearchModelFixture.frost)
        let copies = try await Fixture.copies(user)
        #expect(copies.map(\.catalogPrintID) == [SearchModelFixture.frost])
    }

    // MARK: Return

    @Test func returnAddsTheFirstOptionWithTheSettingsAndSelectsTheText() async throws {
        let model = makeModel()
        model.setCondition(.lightPlayed)
        try await settle(model, "frost")
        await model.submit()?.value

        let copies = try await Fixture.copies(user)
        #expect(copies.count == 1)
        #expect(copies.first?.catalogPrintID == SearchModelFixture.frost)
        #expect(copies.first?.condition == .lightPlayed)
        #expect(copies.first?.finish == .nonfoil)
        #expect(model.selectionRequests == 1)
        #expect(model.log.first?.title == "Frost Shard · TSA #20 · Nonfoil · Light Played")
        #expect(model.log.first?.ownedText == "Now 1 owned")
        #expect(appModel.toasts.current == nil)

        let added = try #require(try await fixture.events(named: "copy_added").first)
        #expect(added["source"] as? String == "quick_add")
        #expect(added["condition"] as? String == "light_played")
    }

    @Test func returnWhileResultsArePendingWaitsAndAddsTheCurrentTextsFirstOption() async throws {
        let model = makeModel()
        probe.hold()
        type(model, "ember")
        try await waitUntil { sleeper.pending.count == 1 }
        sleeper.resumeAll()
        try await waitUntil { probe.heldCount == 1 }

        // New text drops the earlier one at once; Return starts its search without waiting
        // out the debounce, and waits for it.
        model.updateText("frost")
        let add = try #require(model.submit())
        try await waitUntil { probe.heldCount == 2 }
        #expect(model.options.isEmpty)
        probe.release()
        await add.value

        let copies = try await Fixture.copies(user)
        #expect(copies.map(\.catalogPrintID) == [SearchModelFixture.frost])
        #expect(model.options.first?.print.id == SearchModelFixture.frost)
        try await Task.sleep(for: .milliseconds(100))
        #expect(try await Fixture.copies(user).count == 1)
    }

    @Test func returnForTextThatChangesBeforeItsResultsAddsNothing() async throws {
        let model = makeModel()
        probe.hold()
        type(model, "frost")
        let add = try #require(model.submit())
        try await waitUntil { probe.heldCount == 1 }
        model.updateText("frost s")
        probe.release()
        await add.value
        // The text changed after the press: the pressed text's option is no longer current, so
        // nothing is added, and nothing earlier is.
        #expect(try await Fixture.copies(user).isEmpty)
        #expect(model.selectionRequests == 0)
    }

    @Test func foilOnAPrintWithoutFoilAddsNothingAndSaysSo() async throws {
        let model = makeModel()
        model.setFoil(true)
        try await settle(model, "frost")
        await model.submit()?.value
        #expect(try await Fixture.copies(user).isEmpty)
        #expect(model.message == "TSA #20 has no foil finish. Choose another print, or set Finish to Print Default.")
        #expect(model.log.isEmpty)
        #expect(try await fixture.events(named: "copy_added").isEmpty)
        #expect(appModel.toasts.current == nil)
    }

    @Test func foilOnAPrintWithFoilAddsAFoilCopy() async throws {
        let model = makeModel()
        model.setFoil(true)
        model.setSetCode("tsb")
        try await settle(model, "ember")
        await model.submit()?.value
        let copy = try #require(try await Fixture.copies(user).first)
        #expect(copy.catalogPrintID == SearchModelFixture.emberNew)
        #expect(copy.finish == .foil)
        #expect(model.log.first?.title == "Ember Spark · TSB #7 · Foil · Near Mint")
    }

    // MARK: The log

    @Test func theLogIsNewestFirstWithTheOwnedCount() async throws {
        let model = makeModel()
        try await settle(model, "frost")
        await model.submit()?.value
        try await settle(model, "tsb 7")
        await model.submit()?.value
        try await settle(model, "frost s")
        await model.submit()?.value

        #expect(model.log.map(\.title) == [
            "Frost Shard · TSA #20 · Nonfoil · Near Mint",
            "Ember Spark · TSB #7 · Nonfoil · Near Mint",
            "Frost Shard · TSA #20 · Nonfoil · Near Mint",
        ])
        #expect(model.log.map(\.ownedText) == ["Now 2 owned", "Now 1 owned", "Now 1 owned"])
        #expect(appModel.toasts.current == nil)
    }

    @Test func undoMarksEachRowWithItsOutcome() async throws {
        let model = makeModel()
        try await settle(model, "frost")
        for _ in 0..<3 { await model.submit()?.value }
        #expect(model.log.count == 3)
        let rows = model.log
        // The newest is removed; the middle one changed since; the oldest is already gone.
        _ = try await collection.updateCopy(copyID: try #require(rows[1].copyIDs.first), CopyChanges(condition: .damaged))
        try await collection.deleteCopy(copyID: try #require(rows[2].copyIDs.first))

        await model.undo(rows[0].id)
        await model.undo(rows[1].id)
        await model.undo(rows[2].id)
        #expect(model.log.map(\.resultText) == ["Removed", "Kept: changed since it was added", "Already removed"])
        #expect(model.log.allSatisfy { !$0.canUndo })
        #expect(appModel.toasts.current == nil)

        let undos = try await fixture.events(named: "undo")
        #expect(undos.count == 3)
        #expect(undos.allSatisfy { $0["source"] as? String == "quick_add" })
        #expect(undos.map { $0["removed"] as? Int } == [1, 0, 0])
        #expect(undos.map { $0["changed"] as? Int } == [0, 1, 0])
        #expect(undos.map { $0["missing"] as? Int } == [0, 0, 1])
    }

    // MARK: Settings

    @Test func theSettingsSurviveANewModel() async throws {
        let first = makeModel()
        #expect(first.settings == QuickAddModel.Settings(foil: false, condition: .nearMint, setCode: nil))
        first.setFoil(true)
        first.setCondition(.damaged)
        first.setSetCode("tsa")
        let second = makeModel()
        #expect(second.settings == QuickAddModel.Settings(foil: true, condition: .damaged, setCode: "tsa"))
        second.setSetCode(nil)
        #expect(makeModel().settings.setCode == nil)
    }
}
