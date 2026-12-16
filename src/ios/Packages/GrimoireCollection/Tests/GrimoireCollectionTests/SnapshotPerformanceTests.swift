// The snapshot performance gate (task 6.7; design, Global Constraints, Performance): 25,000
// synthetic copies over 5,000 prints snapshot in under 3 s on the simulator. Each print holds
// five copies in three groups (three Near Mint, one Light Played, one Mint), so the snapshot
// builds 15,000 groups, values them, and sorts them by name, by value, and with a search.
import Foundation
import GRDB
import GrimoireData
import Testing
@testable import GrimoireCollection

@Suite struct SnapshotPerformanceTests {
    static let printCount = 5_000
    static let copiesPerPrint = 5

    @Test func twentyFiveThousandCopiesSnapshotUnderTheSimulatorGate() async throws {
        let fixture = try CollectionCatalogFixture(bulkPrints: Self.printCount)
        try await fixture.user.writer.write { db in
            let insert = try db.makeStatement(sql: """
                INSERT INTO copies (id, game, name, set_code, collector_number, catalog_print_id, finish, condition, notes,
                  inserted_at, updated_at)
                VALUES (?, 'mtg', ?, 'TST', ?, ?, 'nonfoil', ?, ?, ?, ?)
                """)
            let conditions = ["near_mint", "near_mint", "light_played", "mint", "near_mint"]
            for index in 0..<(Self.printCount * Self.copiesPerPrint) {
                let print = index % Self.printCount + 1
                let round = index / Self.printCount
                let time = Timestamp.string(from: CollectionCatalogFixture.sourceDate.addingTimeInterval(TimeInterval(index)))
                try insert.execute(arguments: [
                    copyID(index + 1), "Bulk Pebble \(print % 997)", "b\(print)",
                    CollectionCatalogFixture.bulkPrint(print).uuidString.lowercased(), conditions[round],
                    print % 10 == 0 ? "binder \(print % 7)" : nil, time, time,
                ])
            }
        }
        let service = CollectionService(user: fixture.user, catalog: fixture.effective)
        let clock = ContinuousClock()

        var start = clock.now
        let byName = try await service.snapshot(CollectionQuery())
        let nameElapsed = start.duration(to: clock.now)

        start = clock.now
        let byValue = try await service.snapshot(CollectionQuery(text: "binder 3", sort: .value))
        let searchElapsed = start.duration(to: clock.now)

        print("SnapshotPerformanceTests: name \(nameElapsed), search by value \(searchElapsed)")
        #expect(byName.totals.copies == 25_000)
        #expect(byName.totals.groups == 15_000)
        #expect(byName.totals.priced == 15_000)
        #expect(byName.groups.count == 15_000)
        #expect(byValue.matchingGroupCount > 0)
        #expect(byValue.totals == byName.totals)
        #expect(nameElapsed < .seconds(3))
        #expect(searchElapsed < .seconds(3))
    }
}
