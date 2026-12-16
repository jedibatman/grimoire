// EffectiveCatalog (change add-ios-catalog-and-collection, Decisions 9 and 10): a refreshed
// overlay row overrides a print's prices, finishes, and images only when it is `present`
// and fetched after the catalog's source date; identity always comes from the catalog.
import Foundation
import GRDB
import Synchronization
import Testing
@testable import GrimoireData

struct EffectiveCatalogTests {
    private static let afterSource = "2026-12-15T09:00:00Z"
    private static let beforeSource = "2026-11-20T08:00:00Z"

    private static func decimal(_ text: String) -> Decimal { Decimal(string: text, locale: Locale(identifier: "en_US_POSIX"))! }

    @Test func noOverlayGivesTheCatalogsValuesDatedTheSourceDate() async throws {
        let fixture = try OverlayFixture()
        let effective = EffectiveCatalog(catalog: fixture.catalog, user: fixture.user)
        let base = try #require(try await fixture.catalog.catalogPrint(id: OverlayFixture.priced))
        let print = try #require(try await effective.print(id: OverlayFixture.priced))

        #expect(print.base == base)
        #expect(print.prices == base.prices)
        #expect(print.availableFinishes == [.nonfoil, .foil])
        #expect(print.imageFront == base.imageFront)
        #expect(print.imageBack == base.imageBack)
        #expect(print.pricesAsOf == OverlayFixture.sourceDate)
        #expect(print.refreshState == .base)
        #expect(print.id == OverlayFixture.priced)
    }

    @Test func aPresentOverlayFetchedAfterTheSourceDateOverridesPricesFinishesAndImages() async throws {
        let fixture = try OverlayFixture()
        let front = "https://cards.scryfall.io/normal/front/9/9/new-front.jpg?1800000000"
        let back = "https://cards.scryfall.io/normal/back/9/9/new-back.jpg?1800000000"
        // usd_foil and tix are null in the overlay though the catalog prices them.
        try await fixture.addPresent(
            OverlayFixture.priced, fetchedAt: Self.afterSource, finishes: (0, 1, 1),
            prices: ["1.40", nil, "4.10", "1.20", "2.30", nil], imageFront: front, imageBack: back)
        let effective = EffectiveCatalog(catalog: fixture.catalog, user: fixture.user)
        let print = try #require(try await effective.print(id: OverlayFixture.priced))
        let fetched = try #require(Timestamp.date(from: Self.afterSource))

        #expect(print.prices == CatalogPrices(
            usd: Self.decimal("1.40"), usdFoil: nil, usdEtched: Self.decimal("4.10"),
            eur: Self.decimal("1.20"), eurFoil: Self.decimal("2.30"), tix: nil))
        #expect(print.availableFinishes == [.foil, .etched])
        #expect(print.imageFront == URL(string: front))
        #expect(print.imageBack == URL(string: back))
        #expect(print.pricesAsOf == fetched)
        #expect(print.refreshState == .refreshed(at: fetched))
    }

    @Test func anAppliedOverlayWithNoImagesHasNoImages() async throws {
        let fixture = try OverlayFixture()
        try await fixture.addPresent(OverlayFixture.priced, fetchedAt: Self.afterSource, finishes: (1, 0, 0))
        let print = try #require(try await EffectiveCatalog(catalog: fixture.catalog, user: fixture.user).print(id: OverlayFixture.priced))
        #expect(print.imageFront == nil)
        #expect(print.imageBack == nil)
        #expect(print.prices == CatalogPrices(usd: nil, usdFoil: nil, usdEtched: nil, eur: nil, eurFoil: nil, tix: nil))
    }

    @Test(arguments: [beforeSource, OverlayFixture.sourceUpdatedAt])
    func aPresentOverlayFetchedNoLaterThanTheSourceDateIsIgnored(_ fetchedAt: String) async throws {
        let fixture = try OverlayFixture()
        try await fixture.addPresent(
            OverlayFixture.priced, fetchedAt: fetchedAt, finishes: (0, 0, 1), prices: ["9.99", nil, nil, nil, nil, nil])
        let effective = EffectiveCatalog(catalog: fixture.catalog, user: fixture.user)
        let base = try #require(try await fixture.catalog.catalogPrint(id: OverlayFixture.priced))
        let print = try #require(try await effective.print(id: OverlayFixture.priced))

        #expect(print.prices == base.prices)
        #expect(print.availableFinishes == base.availableFinishes)
        #expect(print.imageFront == base.imageFront)
        #expect(print.pricesAsOf == OverlayFixture.sourceDate)
        #expect(print.refreshState == .base)
    }

    @Test func aMissingOverlayKeepsTheBaseValuesAndSaysScryfallNoLongerListsIt() async throws {
        let fixture = try OverlayFixture()
        try await fixture.addMissing(OverlayFixture.priced, fetchedAt: Self.afterSource)
        let effective = EffectiveCatalog(catalog: fixture.catalog, user: fixture.user)
        let base = try #require(try await fixture.catalog.catalogPrint(id: OverlayFixture.priced))
        let print = try #require(try await effective.print(id: OverlayFixture.priced))
        let checked = try #require(Timestamp.date(from: Self.afterSource))

        #expect(print.base == base)
        #expect(print.prices == base.prices)
        #expect(print.availableFinishes == base.availableFinishes)
        #expect(print.imageFront == base.imageFront)
        #expect(print.imageBack == base.imageBack)
        #expect(print.pricesAsOf == OverlayFixture.sourceDate)
        #expect(print.refreshState == .missingOnScryfall(checkedAt: checked))
    }

    @Test func aMissingOverlayOlderThanTheSourceDateIsIgnored() async throws {
        // A newer build retires every older overlay row, whatever its status (Decision 9).
        let fixture = try OverlayFixture()
        try await fixture.addMissing(OverlayFixture.priced, fetchedAt: Self.beforeSource)
        let print = try #require(try await EffectiveCatalog(catalog: fixture.catalog, user: fixture.user).print(id: OverlayFixture.priced))
        #expect(print.refreshState == .base)
    }

    @Test func identityAlwaysComesFromTheCatalog() async throws {
        let fixture = try OverlayFixture()
        try await fixture.addPresent(OverlayFixture.priced, fetchedAt: Self.afterSource, finishes: (1, 1, 1))
        try await fixture.addMissing(OverlayFixture.foilOnly, fetchedAt: Self.afterSource)
        let effective = EffectiveCatalog(catalog: fixture.catalog, user: fixture.user)
        let byID = try await effective.prints(ids: Set(OverlayFixture.emberPrints))
        let byOracle = try await effective.prints(oracleID: OverlayFixture.emberOracle)

        for id in OverlayFixture.emberPrints {
            let base = try #require(try await fixture.catalog.catalogPrint(id: id))
            #expect(try await effective.print(id: id)?.base == base)
            #expect(byID[id]?.base == base)
            #expect(byOracle.first { $0.id == id }?.base == base)
        }
    }

    @Test func theDefaultFinishIsTheFirstOfNonfoilFoilEtchedElseNonfoil() async throws {
        let fixture = try OverlayFixture()
        let effective = EffectiveCatalog(catalog: fixture.catalog, user: fixture.user)
        #expect(try await effective.print(id: OverlayFixture.priced)?.defaultFinish == .nonfoil)
        #expect(try await effective.print(id: OverlayFixture.foilOnly)?.defaultFinish == .foil)
        #expect(try await effective.print(id: OverlayFixture.etchedOnly)?.defaultFinish == .etched)
        #expect(try await effective.print(id: OverlayFixture.undeclared)?.availableFinishes == [])
        #expect(try await effective.print(id: OverlayFixture.undeclared)?.defaultFinish == .nonfoil)

        // An applied overlay's finishes decide it.
        try await fixture.addPresent(OverlayFixture.priced, fetchedAt: Self.afterSource, finishes: (0, 0, 1))
        #expect(try await effective.print(id: OverlayFixture.priced)?.defaultFinish == .etched)
    }

    @Test func offersAcceptsEveryConcreteFinishWhenNoneIsDeclaredAndNeverUnknown() async throws {
        let fixture = try OverlayFixture()
        let effective = EffectiveCatalog(catalog: fixture.catalog, user: fixture.user)
        let undeclared = try #require(try await effective.print(id: OverlayFixture.undeclared))
        let foilOnly = try #require(try await effective.print(id: OverlayFixture.foilOnly))
        let priced = try #require(try await effective.print(id: OverlayFixture.priced))

        #expect([Finish.nonfoil, .foil, .etched].allSatisfy(undeclared.offers))
        #expect(!undeclared.offers(.unknown))
        #expect(foilOnly.offers(.foil))
        #expect(!foilOnly.offers(.nonfoil))
        #expect(!foilOnly.offers(.etched))
        #expect(!foilOnly.offers(.unknown))
        #expect(priced.offers(.nonfoil) && priced.offers(.foil))
        #expect(!priced.offers(.etched))
        #expect(!priced.offers(.unknown))
    }

    @Test func imageURLUsesTheEffectiveImagesAtEachSize() async throws {
        let fixture = try OverlayFixture()
        let effective = EffectiveCatalog(catalog: fixture.catalog, user: fixture.user)
        let base = try #require(try await effective.print(id: OverlayFixture.priced))
        #expect(base.imageURL(.normal) == base.base.imageURL(.normal))
        #expect(base.imageURL(.small) == base.base.imageURL(.small))
        #expect(base.imageURL(.large, back: true) == base.base.imageURL(.large, back: true))
        #expect(try await effective.print(id: OverlayFixture.undeclared)?.imageURL(.small) == nil)

        try await fixture.addPresent(
            OverlayFixture.priced, fetchedAt: Self.afterSource, finishes: (1, 0, 0),
            imageFront: "https://cards.scryfall.io/normal/front/9/9/new.jpg?1800000000")
        let refreshed = try #require(try await effective.print(id: OverlayFixture.priced))
        #expect(refreshed.imageURL(.normal) == URL(string: "https://cards.scryfall.io/normal/front/9/9/new.jpg?1800000000"))
        #expect(refreshed.imageURL(.small) == URL(string: "https://cards.scryfall.io/small/front/9/9/new.jpg?1800000000"))
        #expect(refreshed.imageURL(.small, back: true) == nil)
    }

    @Test func printsByIDsOver1200IDsReadsInChunksAndReturnsEachOnce() async throws {
        let fixture = try OverlayFixture()
        // Every other bulk print has an applied overlay, so the overlay read spans chunks too.
        try await fixture.user.writer.write { db in
            for id in OverlayFixture.bulk.enumerated().filter({ $0.offset.isMultiple(of: 2) }).map(\.element) {
                try db.execute(
                    sql: """
                        INSERT INTO catalog_print_overlay (print_id, status, fetched_at, has_nonfoil, has_foil, has_etched, price_usd)
                        VALUES (?, 'present', ?, 1, 0, 0, '0.05')
                        """,
                    arguments: [id.uuidString.lowercased(), Self.afterSource])
            }
        }
        let effective = EffectiveCatalog(catalog: fixture.catalog, user: fixture.user)
        let ids = Set(OverlayFixture.bulk)
        #expect(ids.count == 1_200)
        #expect(ids.count > 2 * EffectiveCatalog.defaultChunkSize)

        let prints = try await effective.prints(ids: ids.union([OverlayFixture.absent]))
        #expect(prints.count == 1_200)
        #expect(Set(prints.keys) == ids)
        #expect(prints.allSatisfy { $0.key == $0.value.id })
        for (index, id) in OverlayFixture.bulk.enumerated() {
            let price = prints[id]?.prices.usd
            #expect(price == Self.decimal(index.isMultiple(of: 2) ? "0.05" : "0.01"), "\(id)")
        }
        let expected = try #require(try await fixture.catalog.catalogPrint(id: OverlayFixture.bulk[700]))
        #expect(prints[OverlayFixture.bulk[700]]?.base == expected)
    }

    @Test func aPrintTheCatalogLacksResolvesToNil() async throws {
        let fixture = try OverlayFixture()
        // Even an overlay row for it does not make it a print.
        try await fixture.addPresent(OverlayFixture.absent, fetchedAt: Self.afterSource, finishes: (1, 0, 0))
        let effective = EffectiveCatalog(catalog: fixture.catalog, user: fixture.user)
        #expect(try await effective.print(id: OverlayFixture.absent) == nil)
        #expect(try await effective.prints(ids: [OverlayFixture.absent]).isEmpty)
        #expect(try await effective.existingPrintIDs(among: [OverlayFixture.absent, OverlayFixture.priced]) == [OverlayFixture.priced])
    }

    @Test func printsByOracleFollowTheCatalogsOrder() async throws {
        let fixture = try OverlayFixture()
        let effective = EffectiveCatalog(catalog: fixture.catalog, user: fixture.user)
        let expected = try await fixture.catalog.catalogPrints(oracleID: OverlayFixture.emberOracle).map(\.id)
        #expect(expected.count == 4)
        #expect(try await effective.prints(oracleID: OverlayFixture.emberOracle).map(\.id) == expected)
        #expect(try await effective.prints(oracleID: OverlayFixture.absent).isEmpty)
    }

    @Test func withoutAUserDatabaseEveryPrintHasItsBundledValues() async throws {
        let fixture = try OverlayFixture()
        try await fixture.addPresent(OverlayFixture.priced, fetchedAt: Self.afterSource, finishes: (0, 0, 1))
        let effective = EffectiveCatalog(catalog: fixture.catalog, user: nil)
        let base = try #require(try await fixture.catalog.catalogPrint(id: OverlayFixture.priced))
        let print = try #require(try await effective.print(id: OverlayFixture.priced))

        #expect(effective.isCatalogAvailable)
        #expect(print.prices == base.prices)
        #expect(print.availableFinishes == base.availableFinishes)
        #expect(print.refreshState == .base)
        #expect(print.pricesAsOf == OverlayFixture.sourceDate)
        #expect(try await effective.prints(ids: [OverlayFixture.priced])[OverlayFixture.priced]?.refreshState == .base)
    }

    @Test func withoutACatalogEveryPrintResolvesToNil() async throws {
        let fixture = try OverlayFixture()
        let effective = EffectiveCatalog(catalog: nil, user: fixture.user)
        #expect(!effective.isCatalogAvailable)
        #expect(effective.catalog == nil)
        #expect(try await effective.print(id: OverlayFixture.priced) == nil)
        #expect(try await effective.prints(ids: [OverlayFixture.priced]).isEmpty)
        #expect(try await effective.prints(oracleID: OverlayFixture.emberOracle).isEmpty)
        #expect(try await effective.existingPrintIDs(among: [OverlayFixture.priced]).isEmpty)
    }

    /// The SQL of every statement a traced connection runs.
    private final class StatementLog: Sendable {
        private let lines = Mutex<[String]>([])
        var all: [String] { lines.withLock { $0 } }

        /// Traces `reader`'s connection (a single-connection queue) from now on.
        static func tracing(_ reader: any DatabaseReader) async throws -> StatementLog {
            let log = StatementLog()
            try await reader.read { db in
                db.trace(options: .statement) { event in
                    if case let .statement(statement) = event { log.append(statement.sql) }
                }
            }
            return log
        }

        private func append(_ sql: String) { lines.withLock { $0.append(sql) } }
    }

    @Test func aSmallChunkSizeSplitsBothReadsAndStillReturnsEachPrintOnce() async throws {
        let fixture = try OverlayFixture()
        let ids = Array(OverlayFixture.bulk.prefix(20))
        try await fixture.user.writer.write { db in
            for id in ids {
                try db.execute(
                    sql: """
                        INSERT INTO catalog_print_overlay (print_id, status, fetched_at, has_nonfoil, has_foil, has_etched, price_usd)
                        VALUES (?, 'present', ?, 1, 0, 0, '0.05')
                        """,
                    arguments: [id.uuidString.lowercased(), Self.afterSource])
            }
        }
        let catalogLog = try await StatementLog.tracing(fixture.catalog.database)
        let userLog = try await StatementLog.tracing(fixture.user.writer)
        let effective = EffectiveCatalog(catalog: fixture.catalog, user: fixture.user, chunkSize: 7)

        let prints = try await effective.prints(ids: Set(ids))
        #expect(prints.count == 20)
        #expect(Set(prints.keys) == Set(ids))
        #expect(prints.values.allSatisfy { $0.prices.usd == Self.decimal("0.05") })
        // 20 ids at 7 a statement: 7, 7, and 6.
        let printReads = catalogLog.all.filter { $0.contains("FROM prints p") && $0.contains("WHERE p.id IN") }
        let overlayReads = userLog.all.filter { $0.contains("FROM catalog_print_overlay WHERE print_id IN") }
        #expect(printReads.map { $0.count { $0 == "?" } } == [7, 7, 6])
        #expect(overlayReads.map { $0.count { $0 == "?" } } == [7, 7, 6])
    }

    @Test func anUnreadableSourceDateLetsEveryOverlayApplyAndDatesBasePricesTheDistantPast() async throws {
        let fixture = try OverlayFixture(sourceUpdatedAt: "not a date")
        // Fetched before the usual source date, so only the fallback makes it apply.
        try await fixture.addPresent(
            OverlayFixture.priced, fetchedAt: Self.beforeSource, finishes: (0, 1, 0), prices: ["7.00", nil, nil, nil, nil, nil])
        let effective = EffectiveCatalog(catalog: fixture.catalog, user: fixture.user)
        let fetched = try #require(Timestamp.date(from: Self.beforeSource))

        let refreshed = try #require(try await effective.print(id: OverlayFixture.priced))
        #expect(refreshed.refreshState == .refreshed(at: fetched))
        #expect(refreshed.prices.usd == Self.decimal("7.00"))
        #expect(refreshed.pricesAsOf == fetched)

        let unrefreshed = try #require(try await effective.print(id: OverlayFixture.foilOnly))
        #expect(unrefreshed.refreshState == .base)
        #expect(unrefreshed.pricesAsOf == .distantPast)
    }
}
