// CollectionService.updateGroup and updateCopy (task 7.2; design, Decision 13, and the spec's
// "Phone Collection Changes"): partial edits, the web's resize, the print-state rules, and the
// `updated_at` invariant.
import Foundation
import GRDB
import GrimoireData
import Testing
@testable import GrimoireCollection

@Suite struct UpdateTests {
    typealias Fixture = CollectionCatalogFixture

    let fixture: CollectionCatalogFixture
    let clock = TestClock(CollectionCatalogFixture.sourceDate.addingTimeInterval(100))
    let ids = TestIDs()
    let service: CollectionService

    init() throws {
        fixture = try CollectionCatalogFixture()
        service = fixture.service(clock: clock, ids: ids)
    }

    /// Three Light Played foil copies of `allPrices` with notes, inserted at 0, 1, and 2 s.
    private func insertFoilGroup() async throws {
        try await fixture.insert((1...3).map {
            makeCopy(copyID($0), finish: .foil, condition: .lightPlayed, notes: "Binder 3", inserted: TimeInterval($0 - 1))
        })
    }

    /// Expects `body` to throw `error` and leave every row as it was.
    private func expectRefused(
        _ error: CollectionError, sourceLocation: SourceLocation = #_sourceLocation,
        _ body: () async throws -> Void
    ) async throws {
        let before = try await fixture.rows()
        await #expect(throws: error, sourceLocation: sourceLocation) { try await body() }
        #expect(try await fixture.rows() == before, sourceLocation: sourceLocation)
    }

    @Test func aQuantityOnlyChangeKeepsEveryOtherField() async throws {
        try await insertFoilGroup()
        let group = try await service.updateGroup(addressedCopyID: uuid(2), GroupChanges(copies: 5))

        #expect(group.representativeID == uuid(2))
        #expect(group.copyCount == 5)
        #expect(group.finish == .foil)
        #expect(group.condition == .lightPlayed)
        #expect(group.notes == "Binder 3")
        #expect(group.catalogPrintID == Fixture.allPrices)
        #expect(group.copies.prefix(3).map(\.id) == [uuid(1), uuid(2), uuid(3)])
        let added = group.copies.suffix(2)
        #expect(added.map(\.id) == [TestIDs.id("a0000000", 1), TestIDs.id("a0000000", 2)])
        for copy in added {
            #expect(copy.insertedAt == clock.now())
            #expect(copy.updatedAt == copy.insertedAt)
        }
    }

    @Test func loweringAFiveCopyGroupThroughANewerCopyKeepsItAndTheOldestOther() async throws {
        try await fixture.insert((1...5).map { makeCopy(copyID($0), inserted: TimeInterval($0)) })
        let group = try await service.updateGroup(addressedCopyID: uuid(4), GroupChanges(copies: 2))
        #expect(group.copies.map(\.id) == [uuid(1), uuid(4)])
        #expect(group.representativeID == uuid(4))
        #expect(try await fixture.rows().compactMap { $0["id"] } == [copyID(1), copyID(4)])

        let one = try await service.updateGroup(addressedCopyID: uuid(4), GroupChanges(copies: 1))
        #expect(one.copies.map(\.id) == [uuid(4)])
    }

    @Test func raisingAddsCopiesWithTheGroupsFields() async throws {
        try await fixture.insert([
            makeCopy(copyID(1), game: "pokemon", name: "Pocket Critter", setCode: nil, collectorNumber: nil, print: nil,
                     finish: .etched, condition: .damaged, notes: "box"),
        ])
        let group = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(copies: 3))
        #expect(group.copyCount == 3)
        let rows = try await fixture.rows()
        #expect(Set(rows.map { [$0["game"], $0["name"], $0["set_code"], $0["finish"], $0["condition"], $0["notes"]] }) == [
            ["pokemon", "Pocket Critter", nil, "etched", "damaged", "box"],
        ])
    }

    @Test func aPrintChangeTakesTheCatalogIdentityAndKeepsAnOfferedFinish() async throws {
        try await fixture.insert((1...3).map {
            makeCopy(copyID($0), name: "Ember Spark (old name)", finish: .foil, condition: .mint, notes: "Binder 3",
                     inserted: TimeInterval($0))
        })
        let foil = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(printID: Fixture.foilOnly))
        #expect(foil.catalogPrintID == Fixture.foilOnly)
        #expect(foil.name == "Ember Spark")
        #expect(foil.setCode == "TST")
        #expect(foil.collectorNumber == "7")
        #expect(foil.finish == .foil)
        #expect(foil.condition == .mint)
        #expect(foil.notes == "Binder 3")
        #expect(foil.copies.map(\.id) == [uuid(1), uuid(2), uuid(3)])

        let nonfoil = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(printID: Fixture.nonfoilOnly))
        #expect(nonfoil.collectorNumber == "6")
        #expect(nonfoil.finish == .nonfoil)
        #expect(nonfoil.copyCount == 3)

        let etched = try await service.updateGroup(
            addressedCopyID: uuid(1), GroupChanges(printID: Fixture.allPrices, finish: .etched))
        #expect(etched.finish == .etched)
        #expect(etched.collectorNumber == "1")
    }

    @Test func aFinishTheResultingPrintLacksIsRefused() async throws {
        try await fixture.insert([makeCopy(copyID(1), collectorNumber: "6", print: Fixture.nonfoilOnly)])
        try await expectRefused(.finishNotOffered(.foil)) {
            _ = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(finish: .foil))
        }
        try await expectRefused(.finishNotOffered(.etched)) {
            _ = try await service.updateGroup(
                addressedCopyID: uuid(1), GroupChanges(printID: Fixture.foilOnly, finish: .etched))
        }
        try await expectRefused(.finishNotOffered(.foil)) {
            _ = try await service.updateCopy(copyID: uuid(1), CopyChanges(finish: .foil))
        }
    }

    @Test func aStoredFinishThePrintNoLongerOffersRefusesAnEditUntilItIsChanged() async throws {
        try await fixture.insert([makeCopy(copyID(1), collectorNumber: "6", print: Fixture.nonfoilOnly, finish: .foil)])
        try await expectRefused(.finishNotOffered(.foil)) {
            _ = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(condition: .mint))
        }
        let fixed = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(finish: .nonfoil, condition: .mint))
        #expect(fixed.finish == .nonfoil)
    }

    @Test func refreshedFinishesApply() async throws {
        try await fixture.insert([makeCopy(copyID(1), collectorNumber: "6", print: Fixture.nonfoilOnly)])
        try await fixture.addOverlay(
            Fixture.nonfoilOnly, fetchedAt: "2026-12-01T00:00:00Z", usd: "1.50", usdFoil: "3.00", usdEtched: nil)
        let foil = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(finish: .foil))
        #expect(foil.finish == .foil)
    }

    @Test func anMTGGroupWithNoPrintNeedsAValidPrint() async throws {
        try await fixture.insert([makeCopy(copyID(1), name: "Old Bolt", setCode: "OLD", print: nil, finish: .foil)])
        try await expectRefused(.printRequired) {
            _ = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(condition: .mint))
        }
        try await expectRefused(.printRequired) {
            _ = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(copies: 2))
        }
        try await expectRefused(.printRequired) {
            _ = try await service.updateCopy(copyID: uuid(1), CopyChanges(notes: "x"))
        }
        try await expectRefused(.printNotFound) {
            _ = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(printID: Fixture.absent))
        }
        let linked = try await service.updateGroup(
            addressedCopyID: uuid(1), GroupChanges(printID: Fixture.allPrices, condition: .mint))
        #expect(linked.printState == .inCatalog)
        #expect(linked.name == "Ember Spark")
        #expect(linked.setCode == "TST")
        #expect(linked.finish == .foil)
        #expect(linked.condition == .mint)
    }

    @Test func aGroupWhosePrintIsNotInThisCatalogKeepsItsPrintAndFinish() async throws {
        try await fixture.insert((1...2).map {
            makeCopy(copyID($0), name: "Lost Print", setCode: "OLD", collectorNumber: "9a", print: Fixture.absent,
                     finish: .etched, inserted: TimeInterval($0))
        })
        let edited = try await service.updateGroup(
            addressedCopyID: uuid(1), GroupChanges(condition: .heavilyPlayed, notes: "Box 2", copies: 3))
        #expect(edited.printState == .notInCatalog)
        #expect(edited.copyCount == 3)
        for row in try await fixture.rows() {
            #expect(row["catalog_print_id"] == Fixture.absent.uuidString.lowercased())
            #expect(row["finish"] == "etched")
            #expect(row["name"] == "Lost Print")
            #expect(row["set_code"] == "OLD")
            #expect(row["collector_number"] == "9a")
            #expect(row["condition"] == "heavily_played")
            #expect(row["notes"] == "Box 2")
        }
        try await expectRefused(.printRequired) {
            _ = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(finish: .foil))
        }
        let restated = try await service.updateGroup(
            addressedCopyID: uuid(1), GroupChanges(printID: Fixture.absent, finish: .etched))
        #expect(restated.catalogPrintID == Fixture.absent)

        let chosen = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(printID: Fixture.allPrices))
        #expect(chosen.printState == .inCatalog)
        #expect(chosen.finish == .etched)
        #expect(chosen.copyCount == 3)
    }

    @Test func aGroupWhosePrintIsNotInThisCatalogTakesANewPrintWithANewFinish() async throws {
        try await fixture.insert([makeCopy(copyID(1), name: "Lost Print", print: Fixture.absent, finish: .etched)])
        let chosen = try await service.updateGroup(
            addressedCopyID: uuid(1), GroupChanges(printID: Fixture.nonfoilOnly, finish: .nonfoil))
        #expect(chosen.catalogPrintID == Fixture.nonfoilOnly)
        #expect(chosen.finish == .nonfoil)
    }

    @Test func withoutACatalogEveryGroupKeepsItsPrintAndFinish() async throws {
        try await fixture.insert([
            makeCopy(copyID(1), finish: .foil),
            makeCopy(copyID(2), name: "Old Bolt", setCode: "OLD", print: nil, finish: .etched),
            makeCopy(copyID(3), name: "Lost Print", print: Fixture.absent),
            makeCopy(copyID(4), game: "pokemon", name: "Pocket Critter", setCode: nil, collectorNumber: nil, print: nil),
            makeCopy(copyID(5), finish: .unknown),
        ])
        let service = fixture.service(clock: clock, ids: ids, catalog: fixture.withoutCatalog)
        let before = try await fixture.rows()
        for n in 1...5 {
            let group = try await service.updateGroup(
                addressedCopyID: uuid(n), GroupChanges(condition: .damaged, notes: "Shelf", copies: 2))
            #expect(group.printState == .catalogUnavailable)
            #expect(group.copyCount == 2)
            let copy = try await service.updateCopy(copyID: uuid(n), CopyChanges(condition: .mint, notes: .some(nil)))
            #expect(copy.copyCount == 1)
        }
        let kept = Dictionary(uniqueKeysWithValues: try await fixture.rows().map { ($0["id"] ?? "", $0) })
        for row in before {
            let after = try #require(kept[row["id"] ?? ""])
            #expect(after["catalog_print_id"] == row["catalog_print_id"])
            #expect(after["finish"] == row["finish"])
            #expect(after["name"] == row["name"])
            #expect(after["condition"] == "mint")
            #expect(after["notes"] == nil)
        }
        // A finish other than each copy's own: copy 1 is foil, the rest are not.
        for n in 1...5 {
            try await expectRefused(.catalogUnavailable) {
                _ = try await service.updateGroup(addressedCopyID: uuid(n), GroupChanges(printID: Fixture.nonfoilOnly))
            }
            try await expectRefused(.printRequired) {
                _ = try await service.updateGroup(addressedCopyID: uuid(n), GroupChanges(finish: n == 1 ? .etched : .foil))
            }
            try await expectRefused(.printRequired) {
                _ = try await service.updateCopy(copyID: uuid(n), CopyChanges(finish: n == 1 ? .etched : .foil))
            }
        }
    }

    @Test func anUnknownFinishIsKeptButNeverIntroduced() async throws {
        try await fixture.insert([makeCopy(copyID(1), finish: .unknown), makeCopy(copyID(2), notes: "other")])
        let kept = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(condition: .mint))
        #expect(kept.finish == .unknown)
        let restated = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(finish: .unknown, notes: "a"))
        #expect(restated.finish == .unknown)
        let moved = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(printID: Fixture.foilOnly))
        #expect(moved.finish == .unknown)
        try await expectRefused(.unknownFinishNotAllowed) {
            _ = try await service.updateGroup(addressedCopyID: uuid(2), GroupChanges(finish: .unknown))
        }
        try await expectRefused(.unknownFinishNotAllowed) {
            _ = try await service.updateCopy(copyID: uuid(2), CopyChanges(finish: .unknown))
        }
        let concrete = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(finish: .foil))
        #expect(concrete.finish == .foil)
    }

    @Test func updateCopyMovesOneCopyToItsOwnGroup() async throws {
        try await insertFoilGroup()
        let moved = try await service.updateCopy(copyID: uuid(2), CopyChanges(condition: .nearMint))
        #expect(moved.representativeID == uuid(2))
        #expect(moved.copies.map(\.id) == [uuid(2)])
        #expect(moved.condition == .nearMint)
        #expect(moved.notes == "Binder 3")

        let rest = try #require(try await service.group(containing: uuid(3)))
        #expect(rest.representativeID == uuid(3))
        #expect(rest.copies.map(\.id) == [uuid(1), uuid(3)])
        #expect(rest.condition == .lightPlayed)
        let snapshot = try await service.snapshot(CollectionQuery())
        #expect(snapshot.groups.map(\.copyCount).sorted() == [1, 2])
    }

    @Test func everyKeptCopysUpdatedAtIsTheLaterOfNowAndOneSecondAfterItsInsert() async throws {
        try await fixture.insert([
            makeCopy(copyID(1), inserted: 0),
            makeCopy(copyID(2), inserted: 100),
            makeCopy(copyID(3), inserted: 200),
        ])
        clock.set(Fixture.sourceDate.addingTimeInterval(100.6))
        _ = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(notes: "edited"))
        let rows = try await fixture.rows()
        #expect(rows.map { $0["updated_at"] } == [storedTime(100), storedTime(101), storedTime(201)])
        #expect(rows.map { $0["inserted_at"] } == [storedTime(0), storedTime(100), storedTime(200)])
    }

    @Test func anEditInTheAddsSecondIsOneSecondAfterTheInsert() async throws {
        clock.set(Fixture.sourceDate.addingTimeInterval(50.2))
        let added = try await service.add(AddCopiesRequest(identity: .print(Fixture.allPrices), source: .search))
        clock.set(Fixture.sourceDate.addingTimeInterval(50.9))
        _ = try await service.updateCopy(copyID: added.addedCopyIDs[0], CopyChanges(condition: .mint))
        let row = try #require(try await fixture.row(added.addedCopyIDs[0]))
        #expect(row["inserted_at"] == storedTime(50))
        #expect(row["updated_at"] == storedTime(51))
    }

    @Test func notesAndCountsAreValidated() async throws {
        try await insertFoilGroup()
        for copies in [0, 5_001] {
            try await expectRefused(.invalidCount) {
                _ = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(copies: copies))
            }
        }
        try await expectRefused(.fieldTooLong("notes")) {
            _ = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(notes: String(repeating: "n", count: 256)))
        }
        try await expectRefused(.notFound) {
            _ = try await service.updateGroup(addressedCopyID: uuid(9), GroupChanges(condition: .mint))
        }
        try await expectRefused(.notFound) {
            _ = try await service.updateCopy(copyID: uuid(9), CopyChanges(condition: .mint))
        }
        let blank = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(notes: "   "))
        #expect(blank.notes == nil)
        let trimmed = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(notes: " Box "))
        #expect(trimmed.notes == "Box")
        let cleared = try await service.updateGroup(addressedCopyID: uuid(1), GroupChanges(notes: .some(nil)))
        #expect(cleared.notes == nil)
        #expect(cleared.copyCount == 3)
    }

    @Test func aGroupReadKeepsTheRequestedCopyID() async throws {
        try await insertFoilGroup()
        let group = try #require(try await service.group(containing: uuid(3)))
        #expect(group.representativeID == uuid(3))
        #expect(group.copyCount == 3)
        #expect(try await service.group(containing: uuid(9)) == nil)
    }
}
