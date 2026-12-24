// Group detail's model (change add-ios-catalog-and-collection, task 11.2, Decisions 13, 14, 16,
// and 18, and the Event Table): a group edit records one copy_edited with scope `group`,
// `quantity_delta`, and the changed flags; a copy edit records scope `copy`; a confirmed delete
// records one copy_deleted with `copy_count`, and a cancelled one records nothing; Add One More
// is unavailable on `unknown`-finish, no-print, and not-in-catalog MTG groups, and elsewhere adds
// one copy with a toast whose Undo removes it; a refused change shows its toast without an
// action. The edit form's draft keeps a finish the print no longer offers from being saved.
// Opening the group queues its print for a `view` refresh (Decision 8), and never a print-less
// group's or one whose print this catalog lacks. An import that commits under an open form,
// sheet, or confirmation is not undone by it (change add-ios-collection-portability, task 13.2 and
// Decision 18): `imports` writes what a merge or a replace would.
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

    /// Commits what an import would: `copies` added, or put in place of those with their ids, and
    /// `deleting` gone.
    private func imports(_ copies: [Copy] = [], deleting: [UUID] = []) async throws {
        try await user.writer.write { db in
            for id in copies.map(\.id) + deleting {
                try db.execute(sql: "DELETE FROM copies WHERE id = ?", arguments: [id.uuidString.lowercased()])
            }
            for copy in copies { try copy.insert(db) }
        }
    }

    /// `count` new copies that join `group`.
    private func joining(_ group: CollectionGroup, _ count: Int) -> [Copy] {
        (0..<count).map { _ in
            let copy = group.copies[0]
            return Copy(
                id: UUID(), game: copy.game, name: copy.name, setCode: copy.setCode, collectorNumber: copy.collectorNumber,
                catalogPrintID: copy.catalogPrintID, finish: copy.finish, condition: copy.condition, notes: copy.notes,
                insertedAt: copy.insertedAt, updatedAt: copy.updatedAt)
        }
    }

    private func edited(_ copies: [Copy], _ edit: (inout Copy) -> Void) -> [Copy] {
        copies.map { copy in
            var copy = copy
            edit(&copy)
            return copy
        }
    }

    /// Opens `kind` on `model` and answers the group it opened on.
    private func opened(_ kind: GroupDetailModel.Form.Kind, on model: GroupDetailModel) throws -> CollectionGroup {
        model.openForm(kind)
        return try #require(model.form?.group)
    }

    private func print(_ id: UUID) async throws -> EffectivePrint {
        try #require(try await appModel.effectiveCatalog?.print(id: id))
    }

    // MARK: Edits

    @Test func aGroupEditRecordsOneCopyEditedWithTheDeltaAndTheChangedFlags() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 2)
        let saved = await model.saveShown(GroupChanges(condition: .lightPlayed, notes: .some("binder"), copies: 3))
        #expect(saved == .saved)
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

        #expect(await model.saveShown(GroupChanges(condition: .nearMint)) == .saved)
        #expect(model.group?.copyCount == 5)
        let event = try #require(try await fixture.events(named: "copy_edited").first)
        #expect(event["copy_count"] as? Int == 2)
        #expect(event["quantity_delta"] as? Int == 0)
        #expect(event["condition_changed"] as? Bool == true)
    }

    @Test func aNewPrintThatLacksTheFinishChangesBothFlags() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 3, finish: .exactly(.foil))
        #expect(await model.choosePrinting(SearchModelFixture.emberEUR, shown: try #require(model.group)))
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
        #expect(await model.saveShown(addressed, CopyChanges(condition: .lightPlayed)) == .saved)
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
        #expect(await model.saveShown(GroupChanges(finish: .foil)) == .failed)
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
        #expect(await model.saveShown(GroupChanges()) == .saved)
        #expect(await model.saveShown(copy.id, CopyChanges()) == .saved)
        #expect(try await Fixture.copies(user).map(\.updatedAt) == before.map(\.updatedAt))
        #expect(try await fixture.events(named: "copy_edited").isEmpty)
        #expect(model.group?.copyCount == 2)
    }

    // MARK: Imports under an open form

    private static let groupChanged = "This group changed while you were editing. Check it, then save again."
    private static let copyChanged = "This copy changed while you were editing. Check it, then save again."
    private static let groupGone = "Ember Spark is no longer in your collection."
    private static let copyGone = "This copy is no longer in your collection."

    @Test func aMergeThatAddsCopiesUnderAnOpenFormIsKept() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 4)
        let shown = try opened(.editGroup, on: model)
        var draft = EditDraft(group: shown)
        draft.notes = "binder"
        try await imports(joining(shown, 10))
        await model.load()                                    // the screen under the form follows the import
        #expect(model.group?.copyCount == 14)
        let before = try await Fixture.copies(user)

        let outcome = await model.saveGroup(draft.groupChanges, shown: draft.group)
        guard case let .changed(now) = outcome else { Issue.record("\(outcome)"); return }
        #expect(appModel.toasts.current?.message == Self.groupChanged)
        #expect(appModel.toasts.current?.action == nil)
        #expect(try await Fixture.copies(user) == before)
        #expect(try await fixture.events(named: "copy_edited").isEmpty)
        #expect(model.form != nil)
        #expect(model.gone == false)

        draft.take(now)
        #expect(draft.copies == 14)
        #expect(draft.notes == "binder")
        #expect(draft.groupChanges == GroupChanges(notes: "binder"))
        #expect(await model.saveGroup(draft.groupChanges, shown: draft.group) == .saved)
        let copies = try await Fixture.copies(user)
        #expect(copies.count == 14)
        #expect(copies.allSatisfy { $0.notes == "binder" })
        let events = try await fixture.events(named: "copy_edited")
        #expect(events.count == 1)
        #expect(events.first?["copy_count"] as? Int == 14)
        #expect(events.first?["quantity_delta"] as? Int == 0)
    }

    @Test func aSecondImportAfterARefusalIsKeptToo() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 2)
        let shown = try opened(.editGroup, on: model)
        var draft = EditDraft(group: shown)
        draft.condition = .damaged
        draft.copies = 1
        try await imports(joining(shown, 3))
        guard case let .changed(first) = await model.saveGroup(draft.groupChanges, shown: draft.group) else {
            Issue.record("The first import was not noticed"); return
        }
        draft.take(first)
        #expect(draft.copies == 5)                            // the count typed for 2 copies is not kept
        // The second one takes the copy that addressed the group, and adds another.
        try await imports(joining(shown, 1), deleting: [first.representativeID])
        guard case let .changed(second) = await model.saveGroup(draft.groupChanges, shown: draft.group) else {
            Issue.record("The second import was not noticed"); return
        }
        #expect(try await Fixture.copies(user).allSatisfy { $0.condition == .nearMint })
        draft.take(second)
        #expect(draft.copies == 5)
        #expect(await model.saveGroup(draft.groupChanges, shown: draft.group) == .saved)
        let copies = try await Fixture.copies(user)
        #expect(copies.count == 5)
        #expect(copies.allSatisfy { $0.condition == .damaged })
        #expect(model.group?.copyCount == 5)
    }

    @Test func aFieldTheOwnerDidNotTouchKeepsItsImportedValue() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 2)
        let shown = try opened(.editGroup, on: model)
        var draft = EditDraft(group: shown)
        draft.condition = .lightPlayed
        try await imports(edited(shown.copies) { ($0.notes, $0.finish) = ("imported", .foil) })
        #expect(await model.saveGroup(draft.groupChanges, shown: draft.group) == .saved)
        let copies = try await Fixture.copies(user)
        #expect(copies.count == 2)
        #expect(copies.allSatisfy { $0.condition == .lightPlayed && $0.notes == "imported" && $0.finish == .foil })
        let event = try #require(try await fixture.events(named: "copy_edited").first)
        #expect(event["condition_changed"] as? Bool == true)
        #expect(event["notes_changed"] as? Bool == false)
        #expect(event["finish_changed"] as? Bool == false)
    }

    /// The same copies and print, but a finish that the print lacks: the form has to ask for one.
    @Test(arguments: [false, true])
    func anUntouchedFinishThePrintLacksIsAskedFor(_ editsCopy: Bool) async throws {
        let model = try await group(SearchModelFixture.emberEUR, count: 2)
        let id = try #require(model.group?.representativeID)
        let shown = try opened(editsCopy ? .editCopy(id) : .editGroup, on: model)
        var draft = EditDraft(group: shown)
        draft.condition = .damaged
        try await imports(edited(shown.copies) { $0.finish = .foil })
        let before = try await Fixture.copies(user)
        func save() async -> GroupDetailModel.SaveOutcome {
            editsCopy
                ? await model.saveCopy(id, draft.copyChanges, shown: draft.group)
                : await model.saveGroup(draft.groupChanges, shown: draft.group)
        }

        guard case let .changed(now) = await save() else { Issue.record("The form was not told"); return }
        #expect(appModel.toasts.current?.message == (editsCopy ? Self.copyChanged : Self.groupChanged))
        #expect(try await Fixture.copies(user) == before)
        #expect(try await fixture.events(named: "copy_edited").isEmpty)
        draft.take(now)
        #expect(draft.finish == nil)
        #expect(draft.finishNotice == "TSA #146 no longer has a Foil finish. Choose another finish.")
        #expect(draft.canSave == false)
        #expect(draft.condition == .damaged)

        draft.finish = .nonfoil
        #expect(await save() == .saved)
        let saved = try await Fixture.copies(user).filter { $0.finish == .nonfoil && $0.condition == .damaged }
        #expect(saved.count == (editsCopy ? 1 : 2))
    }

    @Test func aCopyMovedToAnotherGroupIsSavedOnTheSecondTry() async throws {
        let other = try await group(SearchModelFixture.emberEUR, count: 2)
        let model = try await group(SearchModelFixture.emberNew, count: 3)
        let copy = try #require(model.group?.copies.last)
        let shown = try opened(.editCopy(copy.id), on: model)
        var draft = EditDraft(group: shown)
        draft.notes = "signed"
        let joined = try #require(other.group?.copies.first)
        try await imports(edited([copy]) {
            ($0.name, $0.setCode, $0.collectorNumber) = (joined.name, joined.setCode, joined.collectorNumber)
            $0.catalogPrintID = joined.catalogPrintID
        })
        let before = try await Fixture.copies(user)

        guard case let .changed(now) = await model.saveCopy(copy.id, draft.copyChanges, shown: draft.group) else {
            Issue.record("The import was not noticed"); return
        }
        #expect(appModel.toasts.current?.message == Self.copyChanged)
        #expect(try await Fixture.copies(user) == before)
        #expect(try await fixture.events(named: "copy_edited").isEmpty)
        #expect(now.catalogPrintID == SearchModelFixture.emberEUR)
        #expect(now.copies.contains { $0.id == copy.id })
        #expect(model.form != nil)
        #expect(model.group?.copyCount == 2)                  // the screen stays with the copies left behind
        #expect(model.group?.catalogPrintID == SearchModelFixture.emberNew)

        draft.take(now)
        #expect(await model.saveCopy(copy.id, draft.copyChanges, shown: draft.group) == .saved)
        let changed = try await Fixture.copies(user).filter { $0.notes == "signed" }
        #expect(changed.map(\.id) == [copy.id])
        #expect(changed.first?.catalogPrintID == SearchModelFixture.emberEUR)
        #expect(try await Fixture.copies(user).count == 5)
    }

    /// Copies whose print is missing, or not in this catalog, are compared by what they store.
    @Test(arguments: [false, true])
    func aPrintingIsChosenForAGroupWithNoneOrAnUnresolvedOne(_ hasPrint: Bool) async throws {
        let model = try await stored(printID: hasPrint ? UUID() : nil)
        let shown = try opened(.choosePrinting, on: model)
        #expect(await model.choosePrinting(SearchModelFixture.emberNew, shown: shown))
        #expect(model.group?.catalogPrintID == SearchModelFixture.emberNew)
        #expect(appModel.toasts.current == nil)
        #expect(try await fixture.events(named: "copy_edited").count == 1)
    }

    @Test func anUnresolvedPrintsGroupAndCopyAreSaved() async throws {
        let model = try await stored(printID: UUID())
        let copy = try #require(model.group?.copies.first)
        var draft = EditDraft(group: try opened(.editGroup, on: model))
        draft.notes = "one"
        #expect(await model.saveGroup(draft.groupChanges, shown: draft.group) == .saved)
        draft = EditDraft(group: try opened(.editCopy(copy.id), on: model))
        draft.notes = "two"
        #expect(await model.saveCopy(copy.id, draft.copyChanges, shown: draft.group) == .saved)
        #expect(try await Fixture.copies(user).map(\.notes) == ["two"])
    }

    @Test func aPrintingChosenAfterTheCopyMovedChangesNothing() async throws {
        let ten = try #require(try await group(SearchModelFixture.emberNew, count: 10).group)
        let model = try await stored(printID: nil)
        let shown = try opened(.choosePrinting, on: model)
        try await imports(edited(shown.copies) {
            ($0.name, $0.setCode, $0.collectorNumber) = (ten.name, ten.setCode, ten.collectorNumber)
            $0.catalogPrintID = ten.catalogPrintID
        })
        let before = try await Fixture.copies(user)
        #expect(await model.choosePrinting(SearchModelFixture.emberEUR, shown: shown))   // the sheet closes
        #expect(appModel.toasts.current?.message == "This group changed, so its printing didn't. Check it, then choose again.")
        #expect(try await Fixture.copies(user) == before)
        #expect(model.group?.copyCount == 11)
        #expect(model.gone == false)
        #expect(try await fixture.events(named: "copy_edited").isEmpty)
    }

    @Test func aFailedPrintingKeepsItsSheetOpen() async throws {
        let model = try await stored(printID: nil)
        let shown = try opened(.choosePrinting, on: model)
        #expect(await model.choosePrinting(UUID(), shown: shown) == false)
        #expect(appModel.toasts.current?.message == "Couldn't save the changes to Ember Spark. Try again.")
        #expect(model.form != nil)
    }

    @Test func aDeleteConfirmedForFewerCopiesDeletesNothing() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 4)
        let shown = try #require(model.group)
        model.requestDeleteGroup()
        let pending = try #require(model.pendingDelete)
        try await imports(joining(shown, 10))
        await model.load()
        #expect(model.deleteTitle == "Delete 4 Copies Of Ember Spark?")   // still the copies it asks about
        #expect(await model.confirmDelete(pending) == false)
        #expect(appModel.toasts.current?.message == "This group changed, so nothing was deleted. Check it, then delete it again.")
        #expect(try await Fixture.copies(user).count == 14)
        #expect(try await fixture.events(named: "copy_deleted").isEmpty)
        #expect(model.gone == false)

        model.requestDeleteGroup()
        #expect(model.deleteTitle == "Delete 14 Copies Of Ember Spark?")
        #expect(await model.confirmDelete(try #require(model.pendingDelete)))
        #expect(try await Fixture.copies(user).isEmpty)
        #expect(try await fixture.events(named: "copy_deleted").first?["copy_count"] as? Int == 14)
    }

    /// The screen reads the group again after an import: what was open closes, and says why.
    @Test func whatIsOpenClosesWhenTheGroupIsGone() async throws {
        for (kind, message) in [
            (GroupDetailModel.Form.Kind.editGroup, Self.groupGone), (.choosePrinting, Self.groupGone),
            (.editCopy(UUID()), Self.copyGone),
        ] {
            let model = try await group(SearchModelFixture.emberNew, count: 2)
            let shown = try opened(kind, on: model)
            try await imports(deleting: shown.copies.map(\.id))
            await model.load()
            #expect(model.form == nil)
            #expect(model.gone)
            let toast = try #require(appModel.toasts.current)
            #expect(toast.message == message)
            appModel.toasts.dismiss(key: GroupDetailModel.toastKey)   // as the screen does when it closes
            #expect(appModel.toasts.current?.id == toast.id)
            appModel.toasts.dismiss()
        }
        let model = try await group(SearchModelFixture.emberNew, count: 2)
        let shown = try #require(model.group)
        model.requestDeleteGroup()
        try await imports(deleting: shown.copies.map(\.id))
        await model.load()
        #expect(model.pendingDelete == nil)
        #expect(model.gone)
        #expect(appModel.toasts.current?.message == Self.groupGone)
    }

    /// The screen follows the copy that addresses it to another group, which a second import
    /// deletes. The form still has a copy of its own, so it stays open.
    @Test func aFormStaysOpenWhileACopyItOpenedOnIsLeft() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 2)
        let shown = try opened(.editGroup, on: model)
        let left = try #require(shown.copies.first { $0.id != shown.representativeID })
        try await imports(edited(shown.copies.filter { $0.id != left.id }) { $0.notes = "imported" })
        await model.load()
        #expect(model.group?.notes == "imported")
        try await imports(deleting: [shown.representativeID])
        await model.load()
        #expect(model.form != nil)
        #expect(model.gone == false)
        #expect(model.group?.copies.map(\.id) == [left.id])
        #expect(appModel.toasts.current == nil)
        guard case let .changed(now) = await model.saveGroup(GroupChanges(notes: "typed"), shown: shown) else {
            Issue.record("The imports were not noticed"); return
        }
        #expect(now.copies.map(\.id) == [left.id])
    }

    @Test func aScreenWithNothingOpenClosesWithoutAToast() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 1)
        try await imports(deleting: try #require(model.group).copies.map(\.id))
        await model.load()
        #expect(model.gone)
        #expect(appModel.toasts.current == nil)
    }

    /// The owner saves, chooses, or confirms before the screen has read the group again.
    @Test func aGroupThatIsGoneCannotBeSavedOrDeleted() async throws {
        for step in 0..<3 {
            let model = try await group(SearchModelFixture.emberNew, count: 2)
            let shown = try opened(step == 1 ? .choosePrinting : .editGroup, on: model)
            try await imports(deleting: shown.copies.map(\.id))
            switch step {
            case 0: #expect(await model.saveGroup(GroupChanges(notes: "typed"), shown: shown) == .gone)
            case 1: #expect(await model.choosePrinting(SearchModelFixture.emberEUR, shown: shown))
            default: #expect(await model.confirmDelete(.group(shown)) == false)
            }
            #expect(model.form == nil)
            #expect(model.gone)
            #expect(appModel.toasts.current?.message == Self.groupGone)
            #expect(try await Fixture.copies(user).isEmpty)
            appModel.toasts.dismiss()
        }
        #expect(try await fixture.events(named: "copy_edited").isEmpty)
        #expect(try await fixture.events(named: "copy_deleted").isEmpty)
    }

    /// Edit Copy closes when its copy is gone, and the group screen stays while it has others.
    @Test(arguments: [false, true])
    func aCopyThatIsGoneClosesItsForm(_ saves: Bool) async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 3)
        let copy = try #require(model.group?.copies.first)
        let shown = try opened(.editCopy(copy.id), on: model)
        try await imports(deleting: [copy.id])
        if saves {
            #expect(await model.saveCopy(copy.id, CopyChanges(notes: "typed"), shown: shown) == .gone)
        } else {
            await model.load()
        }
        #expect(model.form == nil)
        #expect(model.gone == false)
        #expect(model.group?.copyCount == 2)
        #expect(appModel.toasts.current?.message == Self.copyGone)
        #expect(try await Fixture.copies(user).allSatisfy { $0.notes == nil })
        #expect(try await fixture.events(named: "copy_edited").isEmpty)
    }

    @Test func aCopyThatIsGoneCannotBeDeleted() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 3)
        let copy = try #require(model.group?.copies.first)
        model.requestDeleteCopy(copy.id)
        try await imports(deleting: [copy.id])
        #expect(await model.confirmDelete(.copy(copy.id)) == false)
        #expect(appModel.toasts.current?.message == Self.copyGone)
        #expect(model.group?.copyCount == 2)
        #expect(model.gone == false)
        #expect(try await fixture.events(named: "copy_deleted").isEmpty)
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
        #expect(await model.confirmDelete(try #require(model.pendingDelete)))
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
        #expect(draft.groupChanges == GroupChanges(finish: .nonfoil))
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
        #expect(draft.groupChanges == GroupChanges(printID: SearchModelFixture.emberNew, condition: .damaged))
    }

    @Test func aPrintNotInThisCatalogKeepsItsFinish() async throws {
        let model = try await stored(printID: UUID(), finish: .foil)
        let group = try #require(model.group)
        var draft = EditDraft(group: group)
        #expect(draft.finishOptions == [.foil])
        draft.notes = "  "
        draft.copies = 2
        #expect(draft.canSave)
        #expect(draft.groupChanges == GroupChanges(copies: 2))
    }

    // MARK: The edit form after an import

    @Test func aRefusedFormShowsTheGroupsValuesWhereNothingWasTyped() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 2)
        let old = try #require(model.group)
        try await imports(edited(old.copies) { ($0.notes, $0.condition, $0.finish) = ("imported", .mint, .foil) } + joining(old, 1))
        await model.load()
        let now = try #require(model.group)

        var untouched = EditDraft(group: old)
        untouched.copies = 7
        untouched.take(now)
        #expect(untouched == EditDraft(group: now))
        #expect(untouched.copies == 2)
        #expect(untouched.groupChanges == GroupChanges())

        // Each field alone is kept, and the others follow the group.
        let edits: [(GroupChanges, (inout EditDraft) -> Void)] = [
            (GroupChanges(condition: .damaged), { $0.condition = .damaged }),
            (GroupChanges(notes: "typed"), { $0.notes = "typed" }),
        ]
        for (changes, edit) in edits {
            var draft = EditDraft(group: old)
            edit(&draft)
            draft.take(now)
            #expect(draft.groupChanges == changes)
            #expect(draft.copyChanges == CopyChanges(condition: changes.condition, notes: changes.notes))
        }
        var cleared = EditDraft(group: now)
        cleared.notes = ""
        cleared.finish = .nonfoil
        cleared.take(now)
        #expect(cleared.groupChanges == GroupChanges(finish: .nonfoil, notes: .some(nil)))
        #expect(cleared.notes == "")
    }

    /// A stored note can end in what the form trims, a zero-width space here. That is no edit.
    @Test func aNoteIsEditedOnlyWhenItsTextIs() async throws {
        let model = try await group(SearchModelFixture.emberNew, count: 1)
        try await imports(edited(try #require(model.group).copies) { $0.notes = "binder\u{200B}" })
        await model.load()
        let old = try #require(model.group)
        #expect(old.notes == "binder\u{200B}")
        var draft = EditDraft(group: old)
        draft.condition = .damaged
        #expect(draft.groupChanges == GroupChanges(condition: .damaged))
        try await imports(edited(old.copies) { $0.notes = "imported" })
        #expect(await model.saveGroup(draft.groupChanges, shown: draft.group) == .saved)
        #expect(try await Fixture.copies(user).map(\.notes) == ["imported"])

        draft.notes = "typed"
        #expect(draft.groupChanges.notes == "typed")
        draft.notes = ""
        #expect(draft.groupChanges.notes == .some(nil))
    }

    @Test func aChosenPrintingStaysChosen() async throws {
        let old = try #require(try await group(SearchModelFixture.emberNew, count: 1).group)
        let now = try #require(try await group(SearchModelFixture.emberNoPrice, count: 3).group)
        var draft = EditDraft(group: old)
        draft.choose(try await print(SearchModelFixture.emberEUR))
        draft.take(now)
        #expect(draft.print?.id == SearchModelFixture.emberEUR)
        #expect(draft.finish == .nonfoil)
        #expect(draft.groupChanges == GroupChanges(printID: SearchModelFixture.emberEUR))
    }

    @Test func aFinishTheNewPrintLacksIsClearedAndNamed() async throws {
        let old = try #require(try await group(SearchModelFixture.emberNew, count: 1).group)
        let now = try #require(try await group(SearchModelFixture.emberEUR, count: 1).group)
        var draft = EditDraft(group: old)
        draft.finish = .foil
        draft.take(now)
        #expect(draft.finish == nil)
        #expect(draft.finishNotice == "TSA #146 no longer has a Foil finish. Choose another finish.")
        #expect(draft.canSave == false)
        // The choice comes back with a printing that offers it, and goes once another is made.
        var back = draft
        back.take(old)
        #expect(back.groupChanges == GroupChanges(finish: .foil))
        draft.finish = .nonfoil
        #expect(draft.finishNotice == nil)
        #expect(draft.canSave)
        #expect(draft.groupChanges == GroupChanges())
    }

    @Test func anImportedFinishTheChosenPrintingLacksIsClearedAndNamed() async throws {
        let old = try #require(try await group(SearchModelFixture.emberNew, count: 1).group)
        let now = try #require(try await group(SearchModelFixture.emberNew, count: 1, finish: .exactly(.foil)).group)
        var draft = EditDraft(group: old)
        draft.choose(try await print(SearchModelFixture.emberEUR))
        draft.take(now)
        #expect(draft.print?.id == SearchModelFixture.emberEUR)
        #expect(draft.finish == nil)
        #expect(draft.finishNotice == "TSA #146 no longer has a Foil finish. Choose another finish.")
        #expect(draft.canSave == false)
    }

    /// Without a print in this catalog only the stored finish can be saved.
    @Test func aFinishIsClearedWhenTheNewPrintIsNotInThisCatalog() async throws {
        let old = try #require(try await group(SearchModelFixture.emberNew, count: 1).group)
        let now = try #require(try await stored(printID: UUID()).group)
        var draft = EditDraft(group: old)
        draft.finish = .foil
        draft.take(now)
        #expect(draft.finish == nil)
        #expect(draft.finishNotice == "TSB #7 no longer has a Foil finish. Choose another finish.")
        #expect(draft.finishOptions == [.nonfoil])
    }
}

/// Saves over the group on the screen, as a form just opened does.
extension GroupDetailModel {
    fileprivate func saveShown(_ changes: GroupChanges) async -> SaveOutcome {
        guard let group else { return .failed }
        return await saveGroup(changes, shown: group)
    }

    fileprivate func saveShown(_ copyID: UUID, _ changes: CopyChanges) async -> SaveOutcome {
        guard let group else { return .failed }
        return await saveCopy(copyID, changes, shown: group)
    }
}
