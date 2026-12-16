// Add One on card detail (change add-ios-catalog-and-collection, task 10.4, Decisions 14, 16,
// and 17, and the spec's "Phone Owned Counts And Add One" and "Phone Exact Add Undo"): one copy
// in the print's default finish, Near Mint, with no notes; a toast with the web's sentence and
// Undo under the key `add-one`, which a second Add One replaces; copy_added with source
// `search`; Undo, which reports each of its four outcomes and records `undo`; and a failed add,
// which raises "Couldn't add …" in place of the toast and records nothing.
import Foundation
import GRDB
import GrimoireCollection
import GrimoireData
import GrimoireEvents
import Testing

@testable import Grimoire

@MainActor
struct AddOneModelTests {
    let fixture: SearchModelFixture
    let appModel: AppModel
    let model: AddOneModel
    let user: UserDatabase
    let collection: CollectionService

    init() throws {
        fixture = try SearchModelFixture()
        appModel = try fixture.appModel()
        model = AddOneModel(appModel: appModel)
        user = try #require(appModel.userDatabase)
        collection = try #require(appModel.collection)
    }

    private func effectivePrint(_ id: UUID) async throws -> EffectivePrint {
        let effective = try #require(appModel.effectiveCatalog)
        return try #require(try await effective.print(id: id))
    }

    /// Adds one copy of `id` with Add One and answers the copy.
    private func addOne(_ id: UUID) async throws -> Copy {
        let before = Set(try await Fixture.copies(user).map(\.id))
        await model.addOne(try await effectivePrint(id))
        let added = try await Fixture.copies(user).filter { !before.contains($0.id) }
        #expect(added.count == 1)
        return try #require(added.first)
    }

    /// Presses the shown toast's Undo and waits for the toast that reports it.
    private func pressUndo() async throws -> String {
        let shown = try #require(appModel.toasts.current)
        #expect(shown.action?.title == "Undo")
        appModel.toasts.performAction()
        try await waitUntil { appModel.toasts.current != nil && appModel.toasts.current?.id != shown.id }
        return try #require(appModel.toasts.current?.message)
    }

    @Test func addOneSavesOneDefaultCopyAndRaisesTheToastWithUndo() async throws {
        _ = try await collection.add(AddCopiesRequest(identity: .print(SearchModelFixture.emberNew), count: 4, source: .search))
        let copy = try await addOne(SearchModelFixture.emberNew)
        #expect(copy.finish == .nonfoil)
        #expect(copy.condition == .nearMint)
        #expect(copy.notes == nil)
        #expect(copy.catalogPrintID == SearchModelFixture.emberNew)

        let toast = try #require(appModel.toasts.current)
        #expect(toast.message == "Added 1 Ember Spark (TSB #7). You now own 5.")
        #expect(toast.key == "add-one")
        #expect(toast.action?.title == "Undo")

        let added = try await fixture.events(named: "copy_added")
        #expect(added.count == 1)
        #expect(added.first?["source"] as? String == "search")
        #expect(added.first?["count"] as? Int == 1)
        #expect(added.first?["finish"] as? String == "nonfoil")
        #expect(added.first?["condition"] as? String == "near_mint")
        #expect(added.first?["finish_fell_back"] as? Bool == false)
    }

    @Test func aSecondAddOneReplacesTheToastAndItsUndoRemovesTheSecondCopy() async throws {
        let first = try await addOne(SearchModelFixture.emberNew)
        let firstToast = try #require(appModel.toasts.current)
        let second = try await addOne(SearchModelFixture.emberEUR)
        let secondToast = try #require(appModel.toasts.current)
        #expect(secondToast.id != firstToast.id)
        #expect(secondToast.message == "Added 1 Ember Spark (TSA #146). You now own 1.")

        #expect(try await pressUndo() == "Removed the copy of Ember Spark (TSA #146).")
        let left = try await Fixture.copies(user).map(\.id)
        #expect(left == [first.id])
        #expect(!left.contains(second.id))
        #expect(appModel.toasts.current?.action == nil)
    }

    @Test func undoReportsACopyChangedSinceTheAdd() async throws {
        let copy = try await addOne(SearchModelFixture.emberNew)
        _ = try await collection.updateCopy(copyID: copy.id, CopyChanges(condition: .lightPlayed))
        #expect(try await pressUndo()
            == "The copy of Ember Spark (TSB #7) was changed after it was added, so it was kept.")
        #expect(try await Fixture.copies(user).map(\.id) == [copy.id])
    }

    @Test func undoReportsACopyNoLongerInTheCollection() async throws {
        let copy = try await addOne(SearchModelFixture.emberNew)
        try await collection.deleteCopy(copyID: copy.id)
        #expect(try await pressUndo() == "The copy of Ember Spark (TSB #7) is no longer in your collection.")
    }

    @Test func undoReportsACopyItCouldNotRemove() async throws {
        _ = try await addOne(SearchModelFixture.emberNew)
        try await user.writer.write { db in
            try db.execute(sql: "CREATE TEMP TRIGGER refuse_delete BEFORE DELETE ON copies BEGIN SELECT RAISE(ABORT, 'refused'); END")
        }
        #expect(try await pressUndo()
            == "The copy of Ember Spark (TSB #7) could not be removed. Remove it from the collection.")
        #expect(try await fixture.events(named: "undo").isEmpty)
    }

    @Test func eachAnsweredUndoRecordsUndo() async throws {
        let removed = try await addOne(SearchModelFixture.emberNew)
        _ = try await pressUndo()
        let kept = try await addOne(SearchModelFixture.emberNew)
        _ = try await collection.updateCopy(copyID: kept.id, CopyChanges(notes: .some("edited")))
        _ = try await pressUndo()
        let gone = try await addOne(SearchModelFixture.emberEUR)
        try await collection.deleteCopy(copyID: gone.id)
        _ = try await pressUndo()
        #expect(removed.id != kept.id)

        let undos = try await fixture.events(named: "undo")
        #expect(undos.count == 3)
        #expect(undos.allSatisfy { $0["source"] as? String == "search" })
        #expect(undos.map { $0["removed"] as? Int } == [1, 0, 0])
        #expect(undos.map { $0["changed"] as? Int } == [0, 1, 0])
        #expect(undos.map { $0["missing"] as? Int } == [0, 0, 1])
    }

    @Test func aFailedAddReplacesTheToastWithCouldntAddAndRecordsNoCopyAdded() async throws {
        _ = try await addOne(SearchModelFixture.emberNew)
        try await user.writer.write { db in
            try db.execute(sql: "CREATE TEMP TRIGGER refuse_insert BEFORE INSERT ON copies BEGIN SELECT RAISE(ABORT, 'refused'); END")
        }
        let saved = await model.addOne(try await effectivePrint(SearchModelFixture.emberEUR))
        #expect(!saved)
        let toast = try #require(appModel.toasts.current)
        #expect(toast.message == "Couldn't add Ember Spark (TSA #146). Try again.")
        #expect(toast.key == "add-one")
        #expect(toast.action == nil)
        #expect(try await fixture.events(named: "copy_added").count == 1)
    }
}
