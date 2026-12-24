// The effective finishes read inside a write transaction (change add-ios-collection-portability,
// Decision 1), which must be exactly the ones the async reads give.
import Foundation
import GRDB
import Testing
@testable import GrimoireData

struct EffectiveCatalogTransactionTests {
    private static let afterSource = "2026-12-15T09:00:00Z"
    private static let beforeSource = "2026-11-20T08:00:00Z"

    /// The catalog's own finishes of every print in the fixture.
    private static func base(_ fixture: OverlayFixture) async throws -> [UUID: [Finish]] {
        try await EffectiveCatalog(catalog: fixture.catalog, user: nil)
            .prints(ids: Set(OverlayFixture.emberPrints + OverlayFixture.bulk)).mapValues(\.base.availableFinishes)
    }

    @Test func aTransactionReadsTheFinishesTheAsyncReadGives() async throws {
        let fixture = try OverlayFixture()
        // `foilOnly` has no overlay row.
        try await fixture.addPresent(OverlayFixture.priced, fetchedAt: Self.afterSource, finishes: (0, 1, 1))
        try await fixture.addPresent(OverlayFixture.undeclared, fetchedAt: Self.beforeSource, finishes: (1, 1, 1))
        try await fixture.addMissing(OverlayFixture.etchedOnly, fetchedAt: Self.afterSource)
        // Rows of prints far apart in the 1,200, which one statement does not cover.
        for index in [0, 499, 500, 700, 1_199] {
            try await fixture.addPresent(OverlayFixture.bulk[index], fetchedAt: Self.afterSource, finishes: (0, 0, 1))
        }
        try await fixture.addPresent(OverlayFixture.bulk[1], fetchedAt: OverlayFixture.sourceUpdatedAt, finishes: (0, 0, 1))
        // The newest row of all declares none.
        try await fixture.addPresent(OverlayFixture.bulk[2], fetchedAt: Self.afterSource, finishes: (0, 0, 0))

        let effective = EffectiveCatalog(catalog: fixture.catalog, user: fixture.user)
        let base = try await Self.base(fixture)
        let expected = try await effective.prints(ids: Set(base.keys)).mapValues(\.availableFinishes)
        let found = try await fixture.user.writer.write { db in
            #expect(db.isInsideTransaction)
            return try effective.availableFinishes(base: base, in: db)
        }
        #expect(found.count == 1_204)
        #expect(found == expected)
        #expect(found[OverlayFixture.priced] == [.foil, .etched])
        #expect(found[OverlayFixture.undeclared] == [])
        #expect(found[OverlayFixture.foilOnly] == [.foil])
        #expect(found[OverlayFixture.etchedOnly] == [.etched])
        #expect(found.values.count { $0 == [.etched] } == 6)
        #expect(found[OverlayFixture.bulk[1]] == [.nonfoil])
        #expect(found[OverlayFixture.bulk[2]] == [])
    }

    /// The answer is the caller's finishes, not the catalog's, where no row applies.
    @Test func onlyThePrintsOfTheBaseAreAnswered() async throws {
        let fixture = try OverlayFixture()
        try await fixture.addPresent(OverlayFixture.priced, fetchedAt: Self.afterSource, finishes: (0, 0, 1))
        try await fixture.addPresent(OverlayFixture.foilOnly, fetchedAt: Self.afterSource, finishes: (0, 0, 1))
        let effective = EffectiveCatalog(catalog: fixture.catalog, user: fixture.user)
        try await fixture.user.writer.write { db in
            let none = try effective.availableFinishes(base: [:], in: db)
            #expect(none == [:])
            let two = try effective.availableFinishes(
                base: [OverlayFixture.priced: [.nonfoil], OverlayFixture.absent: [.nonfoil, .foil]], in: db)
            #expect(two == [OverlayFixture.priced: [.etched], OverlayFixture.absent: [.nonfoil, .foil]])
        }
    }

    @Test func aRowWrittenEarlierInTheTransactionIsSeen() async throws {
        let fixture = try OverlayFixture()
        let effective = EffectiveCatalog(catalog: fixture.catalog, user: fixture.user)
        try await fixture.user.writer.write { db in
            let base: [UUID: [Finish]] = [OverlayFixture.priced: [.nonfoil, .foil]]
            #expect(try effective.availableFinishes(base: base, in: db) == base)
            try db.execute(
                sql: """
                    INSERT INTO catalog_print_overlay (print_id, status, fetched_at, has_nonfoil, has_foil, has_etched)
                    VALUES (?, 'present', ?, 0, 0, 1)
                    """,
                arguments: [OverlayFixture.priced.uuidString.lowercased(), Self.afterSource])
            #expect(try effective.availableFinishes(base: base, in: db) == [OverlayFixture.priced: [.etched]])
        }
    }
}
