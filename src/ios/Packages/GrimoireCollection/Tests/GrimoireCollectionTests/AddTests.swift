// CollectionService.add(_:) and addBatch(_:) (task 7.1; design, Decisions 13 and 14, and the
// spec's "Phone Copy Add Path"), with an injected clock and id source.
import Foundation
import GRDB
import GrimoireData
import Testing
@testable import GrimoireCollection

@Suite struct AddTests {
    typealias Fixture = CollectionCatalogFixture

    let fixture: CollectionCatalogFixture
    let clock = TestClock()
    let ids = TestIDs()
    let service: CollectionService

    init() throws {
        fixture = try CollectionCatalogFixture()
        service = fixture.service(clock: clock, ids: ids)
    }

    private func request(
        _ identity: CopyIdentity, finish: FinishChoice = .printDefault, condition: Condition = .nearMint,
        notes: String? = nil, count: Int = 1
    ) -> AddCopiesRequest {
        AddCopiesRequest(identity: identity, finish: finish, condition: condition, notes: notes, count: count, source: .search)
    }

    @Test func aPrintAddStoresTheCatalogIdentityInWholeSeconds() async throws {
        clock.set(Fixture.sourceDate.addingTimeInterval(5.75))
        let result = try await service.add(request(.print(Fixture.allPrices)))

        #expect(result.addedCopyIDs == [TestIDs.id("a0000000", 1)])
        let row = try #require(try await fixture.row(result.addedCopyIDs[0]))
        #expect(row["id"] == "a0000000-0000-4000-8000-000000000001")
        #expect(row["game"] == "mtg")
        #expect(row["name"] == "Ember Spark")
        #expect(row["set_code"] == "TST")
        #expect(row["collector_number"] == "1")
        #expect(row["catalog_print_id"] == Fixture.allPrices.uuidString.lowercased())
        #expect(row["finish"] == "nonfoil")
        #expect(row["condition"] == "near_mint")
        #expect(row["notes"] == nil)
        #expect(row["inserted_at"] == storedTime(5))
        #expect(row["updated_at"] == storedTime(5))
        #expect(result.finish == .nonfoil)
        #expect(!result.finishFellBack)
        #expect(result.printCopyCount == 1)
        #expect(result.group.printState == .inCatalog)
        #expect(result.group.copyCount == 1)
    }

    @Test func addedCopyIDsAreSortedByText() async throws {
        let queued = ["c", "a", "b"].map { UUID(uuidString: "\($0)0000000-0000-4000-8000-000000000001")! }
        let service = fixture.service(clock: clock, ids: TestIDs(queued: queued))
        let result = try await service.add(request(.print(Fixture.nonfoilOnly), count: 3))
        #expect(result.addedCopyIDs.map { $0.uuidString.lowercased() } == [
            "a0000000-0000-4000-8000-000000000001", "b0000000-0000-4000-8000-000000000001",
            "c0000000-0000-4000-8000-000000000001",
        ])
    }

    @Test func addingIntoAnExistingIdentityAnswersTheWholeGroupUnderTheLowerNewID() async throws {
        try await fixture.insert((1...3).map { makeCopy(copyID($0), inserted: TimeInterval($0)) })
        let service = fixture.service(clock: clock, ids: TestIDs(queued: [
            UUID(uuidString: "e0000000-0000-4000-8000-000000000001")!,
            UUID(uuidString: "d0000000-0000-4000-8000-000000000001")!,
        ]))
        clock.advance(60)
        let result = try await service.add(request(.print(Fixture.allPrices), count: 2))

        #expect(result.group.copyCount == 5)
        #expect(result.group.representativeID == UUID(uuidString: "d0000000-0000-4000-8000-000000000001")!)
        #expect(result.group.copies.prefix(3).map(\.id) == [uuid(1), uuid(2), uuid(3)])
        #expect(result.addedCopyIDs.count == 2)
        #expect(result.printCopyCount == 5)
    }

    @Test func printCopyCountCountsEveryFinishOfThePrint() async throws {
        try await fixture.insert([
            makeCopy(copyID(1), finish: .foil),
            makeCopy(copyID(2), finish: .etched, condition: .damaged),
            makeCopy(copyID(3), print: Fixture.nonfoilOnly),
        ])
        let result = try await service.add(request(.print(Fixture.allPrices)))
        #expect(result.printCopyCount == 3)
        #expect(result.group.copyCount == 1)
    }

    @Test func thePrintDefaultIsTheFirstOfferedFinishOrNonfoil() async throws {
        #expect(try await service.add(request(.print(Fixture.foilOnly))).finish == .foil)
        #expect(try await service.add(request(.print(Fixture.etchedOnly))).finish == .etched)
        #expect(try await service.add(request(.print(Fixture.noFinishes))).finish == .nonfoil)
        #expect(try await service.add(request(.print(Fixture.allPrices))).finish == .nonfoil)
    }

    @Test func anExactFinishThePrintLacksIsRefusedAndWritesNothing() async throws {
        await #expect(throws: CollectionError.finishNotOffered(.foil)) {
            try await service.add(request(.print(Fixture.nonfoilOnly), finish: .exactly(.foil)))
        }
        #expect(try await fixture.copyCount() == 0)
        let etched = try await service.add(request(.print(Fixture.noFinishes), finish: .exactly(.etched)))
        #expect(etched.finish == .etched)
    }

    @Test func aPreferredFinishFallsBackToThePrintDefault() async throws {
        let fellBack = try await service.add(request(.print(Fixture.nonfoilOnly), finish: .preferred(.foil)))
        #expect(fellBack.finish == .nonfoil)
        #expect(fellBack.finishFellBack)
        #expect(try await fixture.row(fellBack.addedCopyIDs[0])?["finish"] == "nonfoil")

        let offered = try await service.add(request(.print(Fixture.allPrices), finish: .preferred(.foil)))
        #expect(offered.finish == .foil)
        #expect(!offered.finishFellBack)
    }

    @Test func theUnknownFinishIsRefused() async throws {
        for choice in [FinishChoice.exactly(.unknown), .preferred(.unknown)] {
            await #expect(throws: CollectionError.unknownFinishNotAllowed) {
                try await service.add(request(.print(Fixture.allPrices), finish: choice))
            }
        }
        #expect(try await fixture.copyCount() == 0)
    }

    @Test func countsOutsideOneToFiveThousandAreRefused() async throws {
        for count in [0, -1, 5_001] {
            await #expect(throws: CollectionError.invalidCount) {
                try await service.add(request(.print(Fixture.allPrices), count: count))
            }
        }
        #expect(try await fixture.copyCount() == 0)
        let most = try await service.add(request(.print(Fixture.allPrices), count: 5_000))
        #expect(most.addedCopyIDs.count == 5_000)
        #expect(most.group.copyCount == 5_000)
    }

    @Test func notesAreBoundedAndNormalized() async throws {
        await #expect(throws: CollectionError.fieldTooLong("notes")) {
            try await service.add(request(.print(Fixture.allPrices), notes: String(repeating: "é", count: 256)))
        }
        #expect(try await fixture.copyCount() == 0)

        let longest = try await service.add(request(.print(Fixture.allPrices), notes: String(repeating: "é", count: 255)))
        #expect(longest.group.notes?.count == 255)
        let blank = try await service.add(request(.print(Fixture.allPrices), notes: " \n\t "))
        #expect(blank.group.notes == nil)
        #expect(try await fixture.row(blank.addedCopyIDs[0])?["notes"] == nil)
        let trimmed = try await service.add(request(.print(Fixture.allPrices), notes: "  Binder 3 "))
        #expect(trimmed.group.notes == "Binder 3")
    }

    @Test func anUnknownPrintIDIsRefused() async throws {
        await #expect(throws: CollectionError.printNotFound) {
            try await service.add(request(.print(Fixture.absent)))
        }
        #expect(try await fixture.copyCount() == 0)
    }

    @Test func sameAsCopiesTheSourceCopysEightFieldsAndIgnoresTheRequestsOwn() async throws {
        let source = makeCopy(
            copyID(1), name: "Ember Spark", setCode: "TST", collectorNumber: "1", print: Fixture.allPrices,
            finish: .foil, condition: .lightPlayed, notes: "Binder 3")
        try await fixture.insert([source])
        let result = try await service.add(request(
            .sameAs(copyID: uuid(1)), finish: .exactly(.etched), condition: .mint, notes: "Elsewhere"))

        let added = try #require(result.group.copies.first { $0.id == result.addedCopyIDs[0] })
        #expect(added.game == source.game)
        #expect(added.name == source.name)
        #expect(added.setCode == source.setCode)
        #expect(added.collectorNumber == source.collectorNumber)
        #expect(added.catalogPrintID == source.catalogPrintID)
        #expect(added.finish == .foil)
        #expect(added.condition == .lightPlayed)
        #expect(added.notes == "Binder 3")
        #expect(result.group.copyCount == 2)
        #expect(result.finish == .foil)
        #expect(!result.finishFellBack)
        #expect(result.printCopyCount == 2)
    }

    @Test func sameAsKeepsTheStoredTextOfTheSourceCopy() async throws {
        // A copy stored with text the catalog no longer gives keeps it, so the new copy joins its group.
        try await fixture.insert([makeCopy(copyID(1), name: "Ember Spark (old name)", setCode: "TST")])
        let result = try await service.add(request(.sameAs(copyID: uuid(1))))
        #expect(result.group.name == "Ember Spark (old name)")
        #expect(result.group.copyCount == 2)
    }

    @Test func sameAsCopiesAManualIdentity() async throws {
        try await fixture.insert([
            makeCopy(copyID(1), game: "pokemon", name: "Pocket Critter", setCode: nil, collectorNumber: nil, print: nil,
                     finish: .foil, condition: .heavilyPlayed, notes: "binder 3 page 2"),
        ])
        let result = try await service.add(request(.sameAs(copyID: uuid(1)), count: 2))
        #expect(result.group.copyCount == 3)
        #expect(result.group.game == "pokemon")
        #expect(result.group.printState == .manual)
        #expect(result.printCopyCount == nil)
        let row = try #require(try await fixture.row(result.addedCopyIDs[0]))
        #expect(row["set_code"] == nil)
        #expect(row["catalog_print_id"] == nil)
        #expect(row["finish"] == "foil")
    }

    @Test func sameAsRefusesAnUnknownFinishAndAMissingOrAbsentPrint() async throws {
        try await fixture.insert([
            makeCopy(copyID(1), finish: .unknown),
            makeCopy(copyID(2), print: nil),
            makeCopy(copyID(3), name: "Lost Print", setCode: "OLD", print: Fixture.absent),
        ])
        let before = try await fixture.rows()
        await #expect(throws: CollectionError.unknownFinishNotAllowed) {
            try await service.add(request(.sameAs(copyID: uuid(1))))
        }
        await #expect(throws: CollectionError.printRequired) {
            try await service.add(request(.sameAs(copyID: uuid(2))))
        }
        await #expect(throws: CollectionError.printRequired) {
            try await service.add(request(.sameAs(copyID: uuid(3))))
        }
        await #expect(throws: CollectionError.notFound) {
            try await service.add(request(.sameAs(copyID: uuid(9))))
        }
        #expect(try await fixture.rows() == before)
    }

    @Test func everyAddIsRefusedWithoutACatalog() async throws {
        try await fixture.insert([
            makeCopy(copyID(1)),
            makeCopy(copyID(2), game: "pokemon", name: "Pocket Critter", setCode: nil, collectorNumber: nil, print: nil),
        ])
        let before = try await fixture.rows()
        let service = fixture.service(clock: clock, ids: ids, catalog: fixture.withoutCatalog)
        for identity in [CopyIdentity.print(Fixture.allPrices), .sameAs(copyID: uuid(1)), .sameAs(copyID: uuid(2))] {
            await #expect(throws: CollectionError.catalogUnavailable) {
                try await service.add(request(identity))
            }
            await #expect(throws: CollectionError.catalogUnavailable) {
                try await service.addBatch([request(identity)])
            }
        }
        #expect(try await fixture.rows() == before)
    }

    @Test func aBatchAddsEveryIdentityInOrder() async throws {
        try await fixture.insert([makeCopy(copyID(1), finish: .foil)])
        let results = try await service.addBatch([
            request(.print(Fixture.nonfoilOnly), count: 2),
            request(.sameAs(copyID: uuid(1))),
            request(.print(Fixture.foilOnly), condition: .mint, notes: "box"),
        ])
        #expect(results.map(\.group.copyCount) == [2, 2, 1])
        #expect(results.map(\.finish) == [.nonfoil, .foil, .foil])
        #expect(results.flatMap(\.addedCopyIDs).count == 4)
        #expect(try await fixture.copyCount() == 5)
        #expect(try await service.addBatch([]) == [])
    }

    @Test func aBatchWithOneBadIdentityWritesNothing() async throws {
        try await fixture.insert([makeCopy(copyID(1))])
        let before = try await fixture.rows()
        await #expect(throws: CollectionError.printNotFound) {
            try await service.addBatch([
                request(.print(Fixture.nonfoilOnly), count: 3),
                request(.print(Fixture.absent)),
                request(.print(Fixture.foilOnly)),
            ])
        }
        await #expect(throws: CollectionError.finishNotOffered(.foil)) {
            try await service.addBatch([
                request(.print(Fixture.allPrices), count: 3),
                request(.print(Fixture.nonfoilOnly), finish: .exactly(.foil)),
            ])
        }
        #expect(try await fixture.rows() == before)
    }

    @Test func aBatchOverTwentyFiveThousandCopiesIsRefused() async throws {
        let full = Array(repeating: request(.print(Fixture.allPrices), count: 5_000), count: 5)
        await #expect(throws: CollectionError.batchTooLarge) {
            try await service.addBatch(full + [request(.print(Fixture.nonfoilOnly))])
        }
        #expect(try await fixture.copyCount() == 0)
    }

    @Test func anAddNeverChangesAnotherCopy() async throws {
        try await fixture.insert([
            makeCopy(copyID(1)),
            makeCopy(copyID(2), finish: .foil, condition: .lightPlayed, notes: "Binder 3", inserted: 4),
            makeCopy(copyID(3), name: "Lost Print", setCode: "OLD", print: Fixture.absent),
            makeCopy(copyID(4), print: nil),
        ])
        let before = try await fixture.rows()
        clock.advance(3_600)
        let one = try await service.add(request(.print(Fixture.allPrices), count: 2))
        let two = try await service.add(request(.sameAs(copyID: uuid(2))))
        let added = Set((one.addedCopyIDs + two.addedCopyIDs).map { $0.uuidString.lowercased() })
        let after = try await fixture.rows().filter { !added.contains($0["id"] ?? "") }
        #expect(after == before)
    }
}
