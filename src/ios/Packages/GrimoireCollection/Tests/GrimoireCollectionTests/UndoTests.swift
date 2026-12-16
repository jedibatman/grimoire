// CollectionService.undoAdd (task 7.5; design, Decision 16, and the spec's "Phone Exact Add
// Undo"): removes each listed copy whose `updated_at` equals its `inserted_at`, keeps and
// counts the edited ones, and counts ids naming no copy as missing.
import Foundation
import GrimoireData
import Testing
@testable import GrimoireCollection

@Suite struct UndoTests {
    typealias Fixture = CollectionCatalogFixture

    let fixture: CollectionCatalogFixture
    let clock = TestClock(CollectionCatalogFixture.sourceDate.addingTimeInterval(50.2))
    let service: CollectionService

    init() throws {
        fixture = try CollectionCatalogFixture()
        service = fixture.service(clock: clock, ids: TestIDs())
    }

    /// Copies the undo must never touch: a group of the added identity, another group, a manual copy.
    private func insertOthers() async throws {
        try await fixture.insert([
            makeCopy(copyID(1), inserted: 0),
            makeCopy(copyID(2), inserted: 1),
            makeCopy(copyID(3), inserted: 2),
            makeCopy(copyID(4), finish: .foil, notes: "Binder 3"),
            makeCopy(copyID(5), game: "pokemon", name: "Pocket Critter", setCode: nil, collectorNumber: nil, print: nil),
        ])
    }

    private func request(_ identity: CopyIdentity, count: Int = 1) -> AddCopiesRequest {
        AddCopiesRequest(identity: identity, count: count, source: .quickAdd)
    }

    @Test func undoingATwoCopyAddRemovesBothAndNothingElse() async throws {
        try await insertOthers()
        let before = try await fixture.rows()
        let added = try await service.add(request(.print(Fixture.nonfoilOnly), count: 2))
        let outcome = try await service.undoAdd(copyIDs: added.addedCopyIDs)
        #expect(outcome == UndoOutcome(removed: 2, changed: 0, missing: 0))
        #expect(try await fixture.rows() == before)
    }

    @Test func undoingAnAddOneMoreLeavesTheThreeCopyGroup() async throws {
        try await insertOthers()
        let before = try await fixture.rows()
        let added = try await service.add(request(.sameAs(copyID: uuid(2))))
        #expect(added.group.copyCount == 4)
        #expect(try await service.undoAdd(copyIDs: added.addedCopyIDs) == UndoOutcome(removed: 1, changed: 0, missing: 0))
        #expect(try await service.group(containing: uuid(1))?.copyCount == 3)
        #expect(try await fixture.rows() == before)
    }

    @Test func aCopyEditedAfterTheAddIsKeptAndCountedChanged() async throws {
        try await insertOthers()
        let added = try await service.add(request(.print(Fixture.allPrices), count: 2))
        let edited = added.addedCopyIDs[1]
        clock.advance(0.5)                                         // the add's own second
        _ = try await service.updateCopy(copyID: edited, CopyChanges(condition: .lightPlayed))
        let before = try await fixture.rows().filter { $0["id"] != CopyRows.text(added.addedCopyIDs[0]) }

        let outcome = try await service.undoAdd(copyIDs: added.addedCopyIDs)
        #expect(outcome == UndoOutcome(removed: 1, changed: 1, missing: 0))
        #expect(try await fixture.rows() == before)
        #expect(try await fixture.row(edited)?["condition"] == "light_played")
    }

    @Test func aGroupEditAfterTheAddKeepsEveryCopyItTouched() async throws {
        let added = try await service.add(request(.print(Fixture.allPrices), count: 3))
        _ = try await service.updateGroup(addressedCopyID: added.addedCopyIDs[0], GroupChanges(notes: "kept"))
        #expect(try await service.undoAdd(copyIDs: added.addedCopyIDs) == UndoOutcome(removed: 0, changed: 3, missing: 0))
        #expect(try await fixture.copyCount() == 3)
    }

    @Test func aSecondUndoCountsMissing() async throws {
        try await insertOthers()
        let added = try await service.add(request(.print(Fixture.allPrices), count: 2))
        _ = try await service.undoAdd(copyIDs: added.addedCopyIDs)
        let before = try await fixture.rows()
        #expect(try await service.undoAdd(copyIDs: added.addedCopyIDs) == UndoOutcome(removed: 0, changed: 0, missing: 2))
        #expect(try await fixture.rows() == before)
    }

    @Test func anUntouchedCopyWhosePrintIsNotInThisCatalogIsRemoved() async throws {
        try await insertOthers()
        let before = try await fixture.rows()
        try await fixture.insert([makeCopy(copyID(9), name: "Lost Print", print: Fixture.absent, inserted: 30)])
        #expect(try await service.undoAdd(copyIDs: [uuid(9)]) == UndoOutcome(removed: 1, changed: 0, missing: 0))
        #expect(try await fixture.rows() == before)
    }

    @Test func undoWorksWithoutACatalog() async throws {
        try await insertOthers()
        let before = try await fixture.rows()
        try await fixture.insert([makeCopy(copyID(9), inserted: 30), makeCopy(copyID(10), inserted: 30)])
        let service = fixture.service(clock: clock, ids: TestIDs(), catalog: fixture.withoutCatalog)
        #expect(try await service.undoAdd(copyIDs: [uuid(9), uuid(10)]) == UndoOutcome(removed: 2, changed: 0, missing: 0))
        #expect(try await fixture.rows() == before)
    }

    @Test func aMixedListCountsEachIDOnce() async throws {
        let added = try await service.add(request(.print(Fixture.allPrices), count: 2))
        _ = try await service.updateCopy(copyID: added.addedCopyIDs[1], CopyChanges(notes: "kept"))
        let ids = added.addedCopyIDs + added.addedCopyIDs + [uuid(99)]
        #expect(try await service.undoAdd(copyIDs: ids) == UndoOutcome(removed: 1, changed: 1, missing: 1))
        #expect(try await service.undoAdd(copyIDs: []) == UndoOutcome(removed: 0, changed: 0, missing: 0))
    }
}
