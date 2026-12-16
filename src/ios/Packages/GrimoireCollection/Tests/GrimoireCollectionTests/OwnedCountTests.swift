// CollectionService.ownedCounts(oracleIDs:) and printCount(printID:) over OwnedCountIndex
// (task 7.6; design, Decision 15, and the spec's "Phone Owned Counts And Add One").
import Foundation
import GRDB
import GrimoireData
import Testing
@testable import GrimoireCollection

@Suite struct OwnedCountTests {
    typealias Fixture = CollectionCatalogFixture

    let fixture: CollectionCatalogFixture
    let service: CollectionService
    let unknownOracle = UUID(uuidString: "0c1b2c3d-0000-4000-8000-0000000000ff")!

    init() throws {
        fixture = try CollectionCatalogFixture(bulkPrints: 1)
        service = fixture.service(clock: TestClock(), ids: TestIDs())
    }

    @Test func copiesAreCountedPerCardAndPerPrint() async throws {
        try await fixture.insert([
            makeCopy(copyID(1)), makeCopy(copyID(2), condition: .mint), makeCopy(copyID(3), notes: "Binder 3"),
            makeCopy(copyID(4), finish: .foil),
            makeCopy(copyID(5), collectorNumber: "6", print: Fixture.nonfoilOnly),
        ])
        let counts = try await service.ownedCounts(oracleIDs: [Fixture.emberOracle, Fixture.bulkOracle, unknownOracle])
        #expect(counts == [
            Fixture.emberOracle: OwnedCount(copies: 5, byPrint: [Fixture.allPrices: 4, Fixture.nonfoilOnly: 1]),
            Fixture.bulkOracle: OwnedCount(copies: 0, byPrint: [:]),
            unknownOracle: OwnedCount(copies: 0, byPrint: [:]),
        ])
        #expect(try await service.printCount(printID: Fixture.allPrices) == 4)
        #expect(try await service.printCount(printID: Fixture.nonfoilOnly) == 1)
        #expect(try await service.printCount(printID: Fixture.foilOnly) == 0)
    }

    @Test func copiesWithNoPrintOrAPrintTheCatalogLacksAreNeverCounted() async throws {
        try await fixture.insert([
            makeCopy(copyID(1), print: nil),
            makeCopy(copyID(2), name: "Lost Print", print: Fixture.absent),
            makeCopy(copyID(3), game: "pokemon", name: "Pocket Critter", setCode: nil, collectorNumber: nil, print: nil),
            makeCopy(copyID(4), name: "Bulk Pebble", collectorNumber: "b1", print: Fixture.bulkPrint(1)),
        ])
        let counts = try await service.ownedCounts(oracleIDs: [Fixture.emberOracle, Fixture.bulkOracle])
        #expect(counts[Fixture.emberOracle] == OwnedCount(copies: 0, byPrint: [:]))
        #expect(counts[Fixture.bulkOracle] == OwnedCount(copies: 1, byPrint: [Fixture.bulkPrint(1): 1]))
        #expect(try await service.printCount(printID: Fixture.absent) == 0)
    }

    @Test func withoutACatalogNothingIsCounted() async throws {
        try await fixture.insert([makeCopy(copyID(1))])
        let service = fixture.service(clock: TestClock(), ids: TestIDs(), catalog: fixture.withoutCatalog)
        #expect(try await service.ownedCounts(oracleIDs: [Fixture.emberOracle]) == [
            Fixture.emberOracle: OwnedCount(copies: 0, byPrint: [:]),
        ])
        #expect(try await service.printCount(printID: Fixture.allPrices) == 0)
    }

    @Test func theIndexFollowsEveryCommit() async throws {
        #expect(try await service.printCount(printID: Fixture.allPrices) == 0)
        let added = try await service.add(AddCopiesRequest(identity: .print(Fixture.allPrices), count: 3, source: .search))
        #expect(try await service.printCount(printID: Fixture.allPrices) == 3)
        #expect(try await service.ownedCounts(oracleIDs: [Fixture.emberOracle])[Fixture.emberOracle]?.copies == 3)

        _ = try await service.undoAdd(copyIDs: Array(added.addedCopyIDs.prefix(2)))
        #expect(try await service.printCount(printID: Fixture.allPrices) == 1)

        _ = try await service.updateGroup(
            addressedCopyID: added.addedCopyIDs[2], GroupChanges(printID: Fixture.nonfoilOnly, copies: 2))
        #expect(try await service.printCount(printID: Fixture.allPrices) == 0)
        #expect(try await service.printCount(printID: Fixture.nonfoilOnly) == 2)

        // A write that does not go through the service is seen too: the index observes the table.
        try await fixture.insert([makeCopy(copyID(1), finish: .etched)])
        #expect(try await service.printCount(printID: Fixture.allPrices) == 1)

        _ = try await service.deleteGroup(addressedCopyID: added.addedCopyIDs[2])
        #expect(try await service.ownedCounts(oracleIDs: [Fixture.emberOracle])[Fixture.emberOracle] == OwnedCount(
            copies: 1, byPrint: [Fixture.allPrices: 1]))
    }

    @Test func concurrentReadersShareOneIndex() async throws {
        try await fixture.insert([makeCopy(copyID(1)), makeCopy(copyID(2))])
        let service = service
        let counts = try await withThrowingTaskGroup(of: Int.self) { group in
            for _ in 0..<20 { group.addTask { try await service.printCount(printID: Fixture.allPrices) } }
            return try await group.reduce(into: []) { $0.append($1) }
        }
        #expect(counts == Array(repeating: 2, count: 20))
    }
}

@Suite struct OwnedCountPerformanceTests {
    static let printCount = 5_000
    static let copiesPerPrint = 5

    @Test func twentyFiveThousandCopiesRebuildUnderTheSimulatorGate() async throws {
        let fixture = try CollectionCatalogFixture(bulkPrints: Self.printCount)
        try await fixture.user.writer.write { db in
            let insert = try db.makeStatement(sql: """
                INSERT INTO copies (id, game, name, set_code, collector_number, catalog_print_id, finish, condition, notes,
                  inserted_at, updated_at)
                VALUES (?, 'mtg', 'Bulk Pebble', 'TST', ?, ?, 'nonfoil', 'near_mint', NULL, ?, ?)
                """)
            for index in 0..<(Self.printCount * Self.copiesPerPrint) {
                let print = index % Self.printCount + 1
                let time = storedTime(TimeInterval(index))
                try insert.execute(arguments: [
                    copyID(index + 1), "b\(print)", CollectionCatalogFixture.bulkPrint(print).uuidString.lowercased(), time, time,
                ])
            }
        }
        let service = CollectionService(user: fixture.user, catalog: fixture.effective)
        let clock = ContinuousClock()

        var start = clock.now
        let first = try await service.ownedCounts(oracleIDs: [CollectionCatalogFixture.bulkOracle])
        let firstElapsed = start.duration(to: clock.now)

        try await fixture.insert([makeCopy(copyID(30_000), print: CollectionCatalogFixture.bulkPrint(1))])
        start = clock.now
        let second = try await service.printCount(printID: CollectionCatalogFixture.bulkPrint(1))
        let rebuildElapsed = start.duration(to: clock.now)

        print("OwnedCountPerformanceTests: first build \(firstElapsed), rebuild after a commit \(rebuildElapsed)")
        #expect(first[CollectionCatalogFixture.bulkOracle]?.copies == 25_000)
        #expect(first[CollectionCatalogFixture.bulkOracle]?.byPrint.count == 5_000)
        #expect(second == 6)
        #expect(firstElapsed < .seconds(2))
        #expect(rebuildElapsed < .seconds(2))
    }
}
