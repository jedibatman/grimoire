// CollectionService.withResolvedPrints (design, Decision 13): a change whose transaction needs a
// print it did not look up first runs again with that print, so a copy relinked between the
// read before the transaction and the transaction is never taken for one whose print is not in
// this catalog.
import Foundation
import GrimoireData
import Synchronization
import Testing
@testable import GrimoireCollection

@Suite struct ResolvedPrintsTests {
    typealias Fixture = CollectionCatalogFixture

    final class Runs: Sendable {
        private let count = Mutex(0)
        func record() { count.withLock { $0 += 1 } }
        var value: Int { count.withLock { $0 } }
    }

    let fixture: CollectionCatalogFixture
    let service: CollectionService

    init() throws {
        fixture = try CollectionCatalogFixture()
        service = CollectionService(user: fixture.user, catalog: fixture.effective)
    }

    @Test func aPrintNotLookedUpRerunsTheChangeAndThenAnswersItsEffectivePrint() async throws {
        let runs = Runs()
        let print = try await service.withResolvedPrints([]) { _, prints in
            runs.record()
            return try prints.print(Fixture.foilOnly)
        }
        #expect(runs.value == 2)
        #expect(print?.id == Fixture.foilOnly)
        #expect(print?.availableFinishes == [.foil])
    }

    @Test func aPrintTheCatalogLacksIsNilAfterItsLookUp() async throws {
        let runs = Runs()
        let print = try await service.withResolvedPrints([]) { _, prints in
            runs.record()
            return try prints.print(Fixture.absent)
        }
        #expect(runs.value == 2)
        #expect(print == nil)
    }

    @Test func aPrintLookedUpFirstRunsOnce() async throws {
        let runs = Runs()
        let print = try await service.withResolvedPrints([Fixture.nonfoilOnly]) { _, prints in
            runs.record()
            return try prints.print(Fixture.nonfoilOnly)
        }
        #expect(runs.value == 1)
        #expect(print?.id == Fixture.nonfoilOnly)
    }
}
