// Group detail's model (change add-ios-catalog-and-collection, task 11.2, Decisions 13, 14, 16,
// and 18, and the Event Table): a group edit records one copy_edited with scope `group`,
// `quantity_delta`, and the changed flags; a copy edit records scope `copy`; a confirmed delete
// records one copy_deleted with `copy_count`, and a cancelled one records nothing; Add One More
// is unavailable on `unknown`-finish, no-print, and not-in-catalog MTG groups, and elsewhere adds
// one copy with a toast whose Undo removes it; a refused change shows its toast without an
// action. The edit form's draft keeps a finish the print no longer offers from being saved.
// Opening the group queues its print for a `view` refresh (Decision 8), and never a print-less
// group's or one whose print this catalog lacks.
import Foundation
import GRDB
import GrimoireCollection
import GrimoireData
import GrimoireEvents
import Synchronization
import Testing

@testable import Grimoire

@MainActor
struct GroupDetailModelTests {
    let fixture: SearchModelFixture
    let appModel: AppModel
    let collection: CollectionService
    let user: UserDatabase

    init() throws {
        fixture = try SearchModelFixture()
        appModel = try fixture.appModel()
        collection = try #require(appModel.collection)
        user = try #require(appModel.userDatabase)
    }

    /// Adds `count` copies of `printID` and answers a loaded model for their group.
    private func group(
        _ printID: UUID, count: Int, finish: FinishChoice = .printDefault
    ) async throws -> GroupDetailModel {
        let result = try await collection.add(AddCopiesRequest(
            identity: .print(printID), finish: finish, count: count, source: .search))
        let model = GroupDetailModel(appModel: appModel, copyID: result.group.representativeID)
        await model.load()
        #expect(model.group?.copyCount == count)
        return model
    }

    /// Stores one copy as written, outside the add path, and answers a loaded model for it.
    private func stored(printID: UUID?, finish: Finish = .nonfoil) async throws -> GroupDetailModel {
        let date = Date(timeIntervalSince1970: 1_796_724_900)
        let copy = Copy(
            id: UUID(), name: "Ember Spark", setCode: "tsb", collectorNumber: "7", catalogPrintID: printID,
            finish: finish, notes: nil, insertedAt: date, updatedAt: date)
        try await user.writer.write { db in try copy.insert(db) }
        let model = GroupDetailModel(appModel: appModel, copyID: copy.id)
        await model.load()
        return model
    }

    // MARK: Edits

    @Test func aGroupEditRecordsOneCopyEditedWithTheDeltaAndTheChangedFlags() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 2)
        let saved = await model.saveGroup(GroupChanges(condition: .lightPlayed, notes: .some("binder"), copies: 3))
        #expect(saved)
        #expect(model.group?.copyCount == 3)
        #expect(model.group?.condition == .lightPlayed)

        let events = try await fixture.events(named: "copy_edited")
        #expect(events.count == 1)
        let event = try #require(events.first)
        #expect(event["scope"] as? String == "group")
        #expect(event["source"] as? String == "collection")
        #expect(event["copy_count"] as? Int == 3)
        #expect(event["quantity_delta"] as? Int == 1)
        #expect(event["print_changed"] as? Bool == false)
        #expect(event["finish_changed"] as? Bool == false)
        #expect(event["condition_changed"] as? Bool == true)
        #expect(event["notes_changed"] as? Bool == true)
    }

    /// An edit that makes the group match another group merges them; the event counts the
    /// copies the edit changed, not the merged group's.
    @Test func aGroupEditThatMergesCountsTheCopiesItChanged() async throws {
        let played = try await collection.add(AddCopiesRequest(
            identity: .print(SearchModelFixture.emberNew), count: 2, source: .search))
        _ = try await collection.updateGroup(
            addressedCopyID: played.group.representativeID, GroupChanges(condition: .lightPlayed))
        _ = try await collection.add(AddCopiesRequest(identity: .print(SearchModelFixture.emberNew), count: 3, source: .search))
        let model = GroupDetailModel(appModel: appModel, copyID: played.group.representativeID)
        await model.load()
        #expect(model.group?.copyCount == 2)

        #expect(await model.saveGroup(GroupChanges(condition: .nearMint)))
        #expect(model.group?.copyCount == 5)
        let event = try #require(try await fixture.events(named: "copy_edited").first)
        #expect(event["copy_count"] as? Int == 2)
        #expect(event["quantity_delta"] as? Int == 0)
        #expect(event["condition_changed"] as? Bool == true)
    }

    @Test func aNewPrintThatLacksTheFinishChangesBothFlags() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 3, finish: .exactly(.foil))
        #expect(await model.choosePrinting(SearchModelFixture.emberEUR))
        #expect(model.group?.catalogPrintID == SearchModelFixture.emberEUR)
        #expect(model.group?.finish == .nonfoil)
        let event = try #require(try await fixture.events(named: "copy_edited").first)
        #expect(event["quantity_delta"] as? Int == 0)
        #expect(event["print_changed"] as? Bool == true)
        #expect(event["finish_changed"] as? Bool == true)
        #expect(event["condition_changed"] as? Bool == false)
        #expect(event["notes_changed"] as? Bool == false)
    }

    @Test func aCopyEditRecordsScopeCopyAndLeavesTheRestOfTheGroup() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 3)
        let addressed = try #require(model.group?.representativeID)
        // Editing the addressed copy itself: the screen goes on showing the two left behind.
        #expect(await model.saveCopy(addressed, CopyChanges(condition: .lightPlayed)))
        #expect(model.group?.copyCount == 2)
        #expect(model.group?.condition == .nearMint)
        #expect(model.group?.copies.contains { $0.id == addressed } == false)

        let event = try #require(try await fixture.events(named: "copy_edited").first)
        #expect(event["scope"] as? String == "copy")
        #expect(event["copy_count"] as? Int == 1)
        #expect(event["quantity_delta"] as? Int == 0)
        #expect(event["condition_changed"] as? Bool == true)
        #expect(event["notes_changed"] as? Bool == false)
    }

    @Test func aRefusedEditShowsItsToastAndRecordsNothing() async throws {
        let model = try await group(SearchModelFixture.emberEUR, count: 1)
        #expect(await model.saveGroup(GroupChanges(finish: .foil)) == false)
        let toast = try #require(appModel.toasts.current)
        #expect(toast.message == "Couldn't save the changes to Ember Spark. Try again.")
        #expect(toast.action == nil)
        #expect(try await fixture.events(named: "copy_edited").isEmpty)
        #expect(model.group?.finish == .nonfoil)
    }

    @Test func aSaveWithNoChangesWritesAndRecordsNothing() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 2)
        let before = try await Fixture.copies(user)
        let copy = try #require(model.group?.copies.first)
        #expect(await model.saveGroup(GroupChanges()))
        #expect(await model.saveCopy(copy.id, CopyChanges()))
        #expect(try await Fixture.copies(user).map(\.updatedAt) == before.map(\.updatedAt))
        #expect(try await fixture.events(named: "copy_edited").isEmpty)
        #expect(model.group?.copyCount == 2)
    }

    // MARK: Opening

    @Test func openingAGroupOnlineRefreshesItsPrintOnce() async throws {
        let transport = StubTransport()
        let online = try fixture.appModel(transport: transport, network: TestNetworkStatus(available: true))
        let added = try await collection.add(AddCopiesRequest(
            identity: .print(SearchModelFixture.emberNew), count: 2, source: .search))
        let refresher = try #require(online.refresher)
        let runs = await refresher.completedRuns()
        let model = GroupDetailModel(appModel: online, copyID: added.group.representativeID)
        await model.open()
        let first = try #require(model.refreshWork)
        await model.open()
        #expect(model.refreshWork == first)
        #expect(model.group?.copyCount == 2)
        await first.value
        // The refresher starts its run after `refresh` returns; wait for the run to end.
        let run = try #require(await Self.firstRun(runs))
        #expect(run.trigger == .view)

        let posts = transport.requests.filter { $0.httpMethod == "POST" }
        #expect(posts.count == 1)
        let body = try #require(try JSONSerialization.jsonObject(with: posts.first?.httpBody ?? Data()) as? [String: Any])
        let identifiers = try #require(body["identifiers"] as? [[String: String]])
        #expect(identifiers.compactMap { $0["id"] } == [SearchModelFixture.emberNew.uuidString.lowercased()])
    }

    @Test(arguments: [false, true])
    func openingAGroupWithNoPrintOrOneThisCatalogLacksQueuesNothing(_ hasPrint: Bool) async throws {
        let transport = StubTransport()
        let online = try fixture.appModel(transport: transport, network: TestNetworkStatus(available: true))
        let date = Date(timeIntervalSince1970: 1_796_724_900)
        let copy = Copy(
            id: UUID(), name: "Ember Spark", setCode: "tsb", collectorNumber: "7", catalogPrintID: hasPrint ? UUID() : nil,
            finish: .nonfoil, notes: nil, insertedAt: date, updatedAt: date)
        try await user.writer.write { db in try copy.insert(db) }
        let model = GroupDetailModel(appModel: online, copyID: copy.id)
        await model.open()
        #expect(model.group?.printState == (hasPrint ? .notInCatalog : .noPrint))
        #expect(model.refreshWork == nil)
        #expect(transport.requests.isEmpty)
    }

    /// The first run `runs` yields; nil, with a recorded issue, after 5 seconds.
    static func firstRun(_ runs: AsyncStream<RefreshRunSummary>) async -> RefreshRunSummary? {
        let reader = Task {
            var iterator = runs.makeAsyncIterator()
            return await iterator.next()
        }
        let timer = Task {
            try await Task.sleep(for: .seconds(5))
            Issue.record("Timed out waiting for a refresh run to end")
            reader.cancel()
        }
        defer { timer.cancel() }
        return await reader.value
    }

    // MARK: Reading

    @Test func aReadErrorIsNotAMissingGroup() async throws {
        let added = try await collection.add(AddCopiesRequest(
            identity: .print(SearchModelFixture.emberNew), finish: .printDefault, count: 1, source: .search))
        let failing = Mutex(true)
        let collection = collection
        let model = GroupDetailModel(appModel: appModel, copyID: added.group.representativeID, group: { id in
            if failing.withLock({ $0 }) { throw CocoaError(.fileReadUnknown) }
            return try await collection.group(containing: id)
        })
        await model.load()
        #expect(model.gone == false)
        #expect(model.group == nil)
        #expect(model.errorDetails != nil)

        failing.withLock { $0 = false }
        await model.load()
        #expect(model.errorDetails == nil)
        #expect(model.group?.copyCount == 1)
    }

    @Test func aReadThatAnswersLateDoesNotReplaceANewerOne() async throws {
        let added = try await collection.add(AddCopiesRequest(
            identity: .print(SearchModelFixture.emberNew), count: 1, source: .search))
        let held = HeldFirstRead()
        let collection = collection
        let model = GroupDetailModel(appModel: appModel, copyID: added.group.representativeID, group: { id in
            let found = try await collection.group(containing: id)
            await held.pass()
            return found
        })
        let first = Task { await model.load() }
        try await waitUntil { held.calls == 1 }               // the first read has read 1 copy
        _ = try await collection.add(AddCopiesRequest(identity: .print(SearchModelFixture.emberNew), count: 1, source: .search))
        await model.load()
        #expect(model.group?.copyCount == 2)
        held.release()
        await first.value
        #expect(model.group?.copyCount == 2)
    }

    @Test func aBurstOfChangesReadsTheGroupOnce100MillisecondsAfterTheLast() async throws {
        let added = try await collection.add(AddCopiesRequest(
            identity: .print(SearchModelFixture.emberNew), count: 1, source: .search))
        let reads = Mutex(0)
        let collection = collection
        let sleeper = ManualSleeper()
        let model = GroupDetailModel(
            appModel: appModel, copyID: added.group.representativeID, sleep: sleeper.sleep, group: { id in
                reads.withLock { $0 += 1 }
                return try await collection.group(containing: id)
            })
        await model.load()
        let observing = Task { await model.observeChanges() }
        defer { observing.cancel() }
        try await Task.sleep(for: .milliseconds(100))         // let the observation start

        _ = try await collection.add(AddCopiesRequest(identity: .print(SearchModelFixture.emberNew), count: 1, source: .search))
        try await waitUntil { sleeper.pending == [.milliseconds(100)] }
        _ = try await collection.add(AddCopiesRequest(identity: .print(SearchModelFixture.emberNew), count: 1, source: .search))
        try await Task.sleep(for: .milliseconds(100))
        #expect(sleeper.pending.count == 1)                   // the second change restarted the wait
        #expect(reads.withLock { $0 } == 1)
        sleeper.resumeAll()
        try await waitUntil { model.group?.copyCount == 3 }
        #expect(reads.withLock { $0 } == 2)                   // the first load and one reread
    }

    // MARK: Deletes

    @Test func aConfirmedGroupDeleteRecordsOneCopyDeletedWithItsCount() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 2)
        model.requestDeleteGroup()
        #expect(model.deleteTitle == "Delete 2 Copies Of Ember Spark?")
        #expect(model.deleteMessage == "This removes them from your collection. It can't be undone.")
        #expect(await model.confirmDelete(.group))
        #expect(model.gone)
        #expect(try await Fixture.copies(user).isEmpty)

        let events = try await fixture.events(named: "copy_deleted")
        #expect(events.count == 1)
        #expect(events.first?["scope"] as? String == "group")
        #expect(events.first?["source"] as? String == "collection")
        #expect(events.first?["copy_count"] as? Int == 2)
    }

    /// The alert clears its binding, and with it the pending delete, before its Delete action's
    /// task runs; the action passes the delete it showed, so the delete still happens.
    @Test func aDeleteConfirmedAfterTheAlertClosedStillDeletes() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 2)
        model.requestDeleteGroup()
        let pending = try #require(model.pendingDelete)
        model.cancelDelete()
        #expect(await model.confirmDelete(pending))
        #expect(model.gone)
        #expect(try await Fixture.copies(user).isEmpty)
        #expect(try await fixture.events(named: "copy_deleted").count == 1)
    }

    @Test func aCancelledDeleteRecordsNothing() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 1)
        model.requestDeleteGroup()
        #expect(model.deleteTitle == "Delete 1 Copy Of Ember Spark?")
        #expect(model.deleteMessage == "This removes it from your collection. It can't be undone.")
        model.cancelDelete()
        #expect(model.deleteTitle == nil)
        #expect(model.pendingDelete == nil)
        #expect(try await Fixture.copies(user).count == 1)
        #expect(try await fixture.events(named: "copy_deleted").isEmpty)
    }

    @Test func aCopyDeleteAsksAboutThisCopyAndRecordsScopeCopy() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 3)
        let copy = try #require(model.group?.copies.last)
        model.requestDeleteCopy(copy.id)
        #expect(model.deleteTitle == "Delete This Copy?")
        #expect(model.deleteMessage == "This removes it from your collection. It can't be undone.")
        #expect(await model.confirmDelete(.copy(copy.id)))
        #expect(model.group?.copyCount == 2)
        #expect(model.gone == false)
        let event = try #require(try await fixture.events(named: "copy_deleted").first)
        #expect(event["scope"] as? String == "copy")
        #expect(event["copy_count"] as? Int == 1)
    }

    // MARK: Add One More

    @Test func addOneMoreIsUnavailableOnTheThreeHiddenKindsOfGroup() async throws {
        #expect(try await stored(printID: SearchModelFixture.emberNew, finish: .unknown).canAddOneMore == false)
        #expect(try await stored(printID: nil).canAddOneMore == false)
        #expect(try await stored(printID: UUID()).canAddOneMore == false)
        #expect(try await stored(printID: SearchModelFixture.emberNew).canAddOneMore)
    }

    @Test func addOneMoreAddsOneCopyWithAToastWhoseUndoRemovesIt() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 2)
        await model.addOneMore()
        #expect(try await Fixture.copies(user).count == 3)
        let toast = try #require(appModel.toasts.current)
        #expect(toast.message == "Added 1 Ember Spark (TSB #7). This group now has 3.")
        #expect(toast.action?.title == "Undo")
        let added = try #require(try await fixture.events(named: "copy_added").first)
        #expect(added["source"] as? String == "collection")
        #expect(added["count"] as? Int == 1)

        appModel.toasts.performAction()
        try await waitUntil { appModel.toasts.current?.message.hasPrefix("Removed") == true }
        #expect(appModel.toasts.current?.message == "Removed the copy of Ember Spark (TSB #7).")
        #expect(try await Fixture.copies(user).count == 2)
        let undo = try #require(try await fixture.events(named: "undo").first)
        #expect(undo["source"] as? String == "collection")
        #expect(undo["removed"] as? Int == 1)
    }

    // MARK: The edit form

    @Test func aFinishThePrintNoLongerOffersMustBeChanged() async throws {
        let model = try await stored(printID: SearchModelFixture.emberEUR, finish: .foil)
        let group = try #require(model.group)
        var draft = EditDraft(group: group)
        #expect(draft.finish == nil)
        #expect(draft.finishNotice == "TSA #146 no longer has a Foil finish. Choose another finish.")
        #expect(draft.finishOptions == [.nonfoil])
        #expect(draft.canSave == false)
        draft.finish = .nonfoil
        #expect(draft.canSave)
        #expect(draft.groupChanges(from: group) == GroupChanges(finish: .nonfoil))
    }

    @Test func aGroupWithNoPrintingCannotSaveUntilOneIsChosen() async throws {
        let model = try await stored(printID: nil)
        let group = try #require(model.group)
        var draft = EditDraft(group: group)
        draft.condition = .damaged
        #expect(draft.canSave == false)
        let print = try #require(try await appModel.effectiveCatalog?.print(id: SearchModelFixture.emberNew))
        draft.choose(print)
        #expect(draft.canSave)
        #expect(draft.finish == .nonfoil)
        #expect(draft.groupChanges(from: group) == GroupChanges(printID: SearchModelFixture.emberNew, condition: .damaged))
    }

    @Test func aPrintNotInThisCatalogKeepsItsFinish() async throws {
        let model = try await stored(printID: UUID(), finish: .foil)
        let group = try #require(model.group)
        var draft = EditDraft(group: group)
        #expect(draft.finishOptions == [.foil])
        draft.notes = "  "
        draft.copies = 2
        #expect(draft.canSave)
        #expect(draft.groupChanges(from: group) == GroupChanges(copies: 2))
    }
}
