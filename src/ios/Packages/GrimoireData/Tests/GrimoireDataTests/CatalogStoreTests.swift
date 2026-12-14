// The bundled catalog store (design, Decisions 4, 6, and 7): opened read-only with
// immutable=1, checked against its manifest, and read with exact decimal prices.
import Foundation
import GRDB
import Testing
@testable import GrimoireData

struct CatalogStoreOpenTests {
    @Test func opensReadOnlyAndLeavesNoFileBesideTheCatalog() async throws {
        let fixture = try CatalogFixture()
        defer { withExtendedLifetime(fixture) {} }
        let before = try fixture.folder.snapshot()
        let store = try fixture.open()
        _ = try await store.card(id: CatalogFixture.emberSparkOracle)
        _ = try await store.searchNames(prefix: "emb", limit: 5)
        #expect(throws: DatabaseError.self) {
            try store.database.read { try $0.execute(sql: "DELETE FROM sets") }
        }
        #expect(try fixture.folder.fileNames() == ["catalog-manifest.json", "catalog.sqlite"])
        try #expect(fixture.folder.snapshot() == before)
    }

    @Test func theConnectionIsImmutable() throws {
        let fixture = try CatalogFixture()
        defer { withExtendedLifetime(fixture) {} }
        let store = try fixture.open()
        #expect(store.database.configuration.readonly)
        // An immutable connection takes no locks: it reads while another connection holds an
        // exclusive lock, which would make an ordinary read-only connection fail as busy.
        let locker = try DatabaseQueue(path: fixture.databaseURL.path)
        try locker.writeWithoutTransaction { db in
            try db.execute(sql: "BEGIN EXCLUSIVE")
            defer { try? db.execute(sql: "ROLLBACK") }
            let sets = try store.database.read { try Int.fetchOne($0, sql: "SELECT count(*) FROM sets") }
            #expect(sets == 2)
        }
        try locker.close()
    }

    @Test func readsTheManifest() throws {
        let fixture = try CatalogFixture(catalogSHA256: String(repeating: "9", count: 64))
        defer { withExtendedLifetime(fixture) {} }
        let store = try fixture.open()
        #expect(store.manifest.format == "grimoire-ios-catalog")
        #expect(store.manifest.schemaVersion == 1)
        #expect(store.manifest.catalogSHA256 == String(repeating: "9", count: 64))
        #expect(store.manifest.counts == CatalogManifest.Counts(oracleCards: 3, prints: 5, sets: 2, symbols: 1))
        #expect(store.manifest.seed.sourceUpdatedAt == "2026-11-27T10:06:22Z")
        #expect(store.manifest.seed.manifestSHA256 == String(repeating: "d", count: 64))
        #expect(store.manifest.sqliteVersion == "3.53.0")
    }

    @Test func aSchemaVersionThisBuildDoesNotExpectIsRefused() throws {
        let fixture = try CatalogFixture(userVersion: 2)
        #expect(throws: CatalogStoreError.schemaMismatch(expected: 1, found: 2)) { try fixture.open() }
    }

    @Test(arguments: ["oracleCards", "prints", "sets", "symbols"])
    func aManifestCountThatDiffersFromTheCatalogIsRefused(_ count: String) throws {
        let fixture = try CatalogFixture(manifestCounts: { counts in
            switch count {
            case "oracleCards": counts.oracleCards += 1
            case "prints": counts.prints += 1
            case "sets": counts.sets += 1
            default: counts.symbols += 1
            }
        })
        #expect(throws: CatalogStoreError.manifestMismatch) { try fixture.open() }
    }

    @Test func aManifestSchemaVersionThatDiffersFromTheCatalogIsRefused() throws {
        let fixture = try CatalogFixture(manifestSchemaVersion: 2)
        #expect(throws: CatalogStoreError.manifestMismatch) { try fixture.open() }
    }

    @Test func aMissingCatalogOrManifestIsMissing() throws {
        let fixture = try CatalogFixture()
        let absent = fixture.folder.url.appending(path: "absent.sqlite")
        #expect(throws: CatalogStoreError.missing) {
            try CatalogStore(databaseURL: absent, manifestURL: fixture.manifestURL)
        }
        #expect(throws: CatalogStoreError.missing) {
            try CatalogStore(databaseURL: fixture.databaseURL, manifestURL: fixture.folder.url.appending(path: "absent.json"))
        }
        #expect(throws: CatalogStoreError.missing) { try CatalogStore.bundled(in: Bundle(for: BundleMarker.self)) }
    }

    @Test func aFileThatIsNotSQLiteIsUnreadable() throws {
        let fixture = try CatalogFixture()
        try Data(String(repeating: "Not a catalog.\n", count: 512).utf8).write(to: fixture.databaseURL)
        #expect(throws: CatalogStoreError.unreadable) { try fixture.open() }
    }

    @Test func aManifestThatIsNotJSONIsUnreadable() throws {
        let fixture = try CatalogFixture()
        try Data("{".utf8).write(to: fixture.manifestURL)
        #expect(throws: CatalogStoreError.unreadable) { try fixture.open() }
    }

    @Test func theBundledSchemaIsTheCatalogSchema() throws {
        let sql = try CatalogStore.schemaSQL()
        #expect(sql.contains("CREATE VIRTUAL TABLE oracle_search USING fts5"))
        #expect(sql.contains("PRAGMA user_version = \(CatalogStore.schemaVersion);"))
        #expect(CatalogStore.schemaVersion == 1)
    }
}

struct CatalogStoreReadTests {
    @Test func cardDecodesFacesColoursKeywordsAndLegalities() async throws {
        let fixture = try CatalogFixture()
        defer { withExtendedLifetime(fixture) {} }
        let store = try fixture.open()
        let card = try #require(try await store.card(id: CatalogFixture.tidalWispOracle))
        #expect(card.name == "Tidal Wisp // Deep Wisp")
        #expect(card.layout == "transform")
        #expect(card.manaCost == nil)
        #expect(card.manaValue == 2)
        #expect(card.colors == "U")
        #expect(card.colorIdentity == "U")
        #expect(card.keywords == ["Flying", "Transform"])
        #expect(card.printCount == 1)
        #expect(card.faces.map(\.index) == [0, 1])
        #expect(card.faces[0] == CatalogFace(
            index: 0, name: "Tidal Wisp", manaCost: "{1}{U}", typeLine: "Creature — Spirit", oracleText: "Flying",
            power: "1", toughness: "1", loyalty: nil, defense: nil))
        #expect(card.faces[1].name == "Deep Wisp")

        let ember = try #require(try await store.card(id: CatalogFixture.emberSparkOracle))
        #expect(ember.legalities == ["commander": .legal, "modern": .banned, "pauper": .notLegal, "vintage": .restricted])
        #expect(ember.faces.isEmpty)
        #expect(ember.keywords.isEmpty)
        #expect(ember.reserved == false)
        #expect(ember.typeLine == "Instant")

        let vault = try #require(try await store.card(id: CatalogFixture.lumenVaultOracle))
        #expect(vault.colors == "")
        #expect(vault.reserved)
        #expect(try await store.card(id: UUID()) == nil)
    }

    @Test func catalogPrintDecodesExactPrices() async throws {
        let fixture = try CatalogFixture()
        defer { withExtendedLifetime(fixture) {} }
        let store = try fixture.open()
        let print = try #require(try await store.catalogPrint(id: CatalogFixture.emberSparkAlpha))
        #expect(print.prices.usd == Decimal(sign: .plus, exponent: -2, significand: 25))
        #expect(print.prices.usd == Decimal(string: "0.25"))
        #expect(print.prices.usdFoil == nil)
        #expect(print.prices.usdEtched == Decimal(sign: .plus, exponent: -1, significand: 11))
        #expect(print.prices.eur == Decimal(sign: .plus, exponent: -2, significand: 20))
        #expect(print.prices.eurFoil == nil)
        #expect(print.prices.tix == Decimal(sign: .plus, exponent: -2, significand: 1))
        #expect(print.oracleID == CatalogFixture.emberSparkOracle)
        #expect(print.setCode == "lea")
        #expect(print.setName == "Invented Alpha")
        #expect(print.collectorNumber == "161")
        #expect(print.lang == "en")
        #expect(print.releasedAt == "1993-08-05")
        #expect(print.artist == "An Invented Artist")
        #expect(print.borderColor == "black")
        #expect(print.imageStatus == "highres_scan")

        let promo = try #require(try await store.catalogPrint(id: CatalogFixture.emberSparkPromo))
        #expect(promo.prices == CatalogPrices(usd: nil, usdFoil: nil, usdEtched: nil, eur: nil, eurFoil: nil, tix: nil))
        #expect(promo.imageFront == nil)
        #expect(promo.imageURL(.small) == nil)
        #expect(try await store.catalogPrint(id: UUID()) == nil)
    }

    @Test func availableFinishesFollowNonfoilFoilEtchedOrder() async throws {
        let fixture = try CatalogFixture()
        defer { withExtendedLifetime(fixture) {} }
        let store = try fixture.open()
        #expect(try await store.catalogPrint(id: CatalogFixture.emberSparkAlpha)?.availableFinishes == [.nonfoil, .etched])
        #expect(try await store.catalogPrint(id: CatalogFixture.emberSparkM10)?.availableFinishes == [.nonfoil, .foil])
        #expect(try await store.catalogPrint(id: CatalogFixture.emberSparkPromo)?.availableFinishes == [])
    }

    @Test func imageURLReplacesTheNormalSegment() async throws {
        let fixture = try CatalogFixture()
        defer { withExtendedLifetime(fixture) {} }
        let store = try fixture.open()
        let print = try #require(try await store.catalogPrint(id: CatalogFixture.tidalWispM10))
        let front = try #require(print.imageFront?.absoluteString)
        #expect(front.contains("/normal/front/"))
        #expect(print.imageURL(.normal) == print.imageFront)
        #expect(print.imageURL(.small)?.absoluteString == front.replacingOccurrences(of: "/normal/", with: "/small/"))
        #expect(print.imageURL(.large)?.absoluteString == front.replacingOccurrences(of: "/normal/", with: "/large/"))
        let back = try #require(print.imageBack?.absoluteString)
        #expect(print.imageURL(.small, back: true)?.absoluteString == back.replacingOccurrences(of: "/normal/", with: "/small/"))
        #expect(print.imageURL(.small)?.query == "1700000000")

        let single = try #require(try await store.catalogPrint(id: CatalogFixture.emberSparkAlpha))
        #expect(single.imageBack == nil)
        #expect(single.imageURL(.large, back: true) == nil)
    }

    @Test func printsOfAnOracleCardAreNewestFirstThenById() async throws {
        let fixture = try CatalogFixture()
        defer { withExtendedLifetime(fixture) {} }
        let store = try fixture.open()
        let prints = try await store.catalogPrints(oracleID: CatalogFixture.emberSparkOracle)
        #expect(prints.map(\.id) == [CatalogFixture.emberSparkPromo, CatalogFixture.emberSparkM10, CatalogFixture.emberSparkAlpha])
        #expect(try await store.catalogPrints(oracleID: UUID()).isEmpty)
    }

    @Test func printsBySetCodeIgnoreTheSetCodesCase() async throws {
        let fixture = try CatalogFixture()
        defer { withExtendedLifetime(fixture) {} }
        let store = try fixture.open()
        #expect(try await store.catalogPrints(setCode: "LEA", collectorNumber: "161").map(\.id) == [CatalogFixture.emberSparkAlpha])
        #expect(try await store.catalogPrints(setCode: "lea", collectorNumber: "161").map(\.id) == [CatalogFixture.emberSparkAlpha])
        #expect(try await store.catalogPrints(setCode: "LEA", collectorNumber: "162").isEmpty)
    }

    @Test func setByCode() async throws {
        let fixture = try CatalogFixture()
        defer { withExtendedLifetime(fixture) {} }
        let store = try fixture.open()
        let set = try #require(try await store.set(code: "LEA"))
        #expect(set == CatalogSet(
            code: "lea", name: "Invented Alpha", setType: "core", releasedAt: "1993-08-05", parentSetCode: nil,
            cardCount: 295, digital: false, iconSVGURL: URL(string: "https://svgs.scryfall.io/sets/lea.svg")))
        #expect(set.id == "lea")
        #expect(try await store.set(code: "m10")?.iconSVGURL == nil)
        #expect(try await store.set(code: "zzz") == nil)
    }

    @Test func searchNamesMatchesPrefixesThroughFTS5() async throws {
        let fixture = try CatalogFixture()
        defer { withExtendedLifetime(fixture) {} }
        let store = try fixture.open()
        #expect(try await store.searchNames(prefix: "emb", limit: 10) == [
            CatalogSearchHit(oracleID: CatalogFixture.emberSparkOracle, name: "Ember Spark", typeLine: "Instant"),
        ])
        #expect(try await store.searchNames(prefix: "lumen va", limit: 10).map(\.oracleID) == [CatalogFixture.lumenVaultOracle])
        #expect(try await store.searchNames(prefix: "Lúm", limit: 10).map(\.oracleID) == [CatalogFixture.lumenVaultOracle])
        #expect(try await store.searchNames(prefix: "wisp", limit: 10).map(\.oracleID) == [CatalogFixture.tidalWispOracle])
        // Name only: the type line and Oracle text are not searched here.
        #expect(try await store.searchNames(prefix: "artif", limit: 10).isEmpty)
        #expect(try await store.searchNames(prefix: "\"emb", limit: 10).map(\.oracleID) == [CatalogFixture.emberSparkOracle])
        #expect(try await store.searchNames(prefix: "e", limit: 10).isEmpty == false)
        #expect(try await store.searchNames(prefix: "  ", limit: 10).isEmpty)
        // A NUL is stripped; a word with no letter or digit (the "//" of a split card) is dropped.
        #expect(try await store.searchNames(prefix: "emb\u{0}er", limit: 10).map(\.oracleID) == [CatalogFixture.emberSparkOracle])
        #expect(try await store.searchNames(prefix: "ember\u{0}spark", limit: 10).isEmpty)
        #expect(try await store.searchNames(prefix: "Tidal // Deep", limit: 10).map(\.oracleID) == [CatalogFixture.tidalWispOracle])
        #expect(try await store.searchNames(prefix: "Fire // Ice", limit: 10).isEmpty)
        #expect(try await store.searchNames(prefix: "//", limit: 10).isEmpty)
        #expect(try await store.searchNames(prefix: "emb", limit: 0).isEmpty)
    }

    @Test func searchNamesUsesTheFTSIndex() throws {
        let fixture = try CatalogFixture()
        defer { withExtendedLifetime(fixture) {} }
        let store = try fixture.open()
        let plan = try store.database.read { db in
            try Row.fetchAll(db, sql: "EXPLAIN QUERY PLAN \(CatalogStore.searchNamesSQL)", arguments: ["name : \"emb\"*", 5])
                .map { $0["detail"] as String? ?? "" }
        }
        #expect(plan.contains { $0.contains("VIRTUAL TABLE INDEX") && $0.contains("oracle_search") })
    }

    @Test func existingPrintIDsAnswersOnlyThePrintsTheCatalogHolds() async throws {
        let fixture = try CatalogFixture()
        defer { withExtendedLifetime(fixture) {} }
        let store = try fixture.open()
        let unknown = UUID()
        let asked: Set<UUID> = [CatalogFixture.emberSparkAlpha, CatalogFixture.tidalWispM10, unknown]
        #expect(try await store.existingPrintIDs(among: asked) == [CatalogFixture.emberSparkAlpha, CatalogFixture.tidalWispM10])
        #expect(try await store.existingPrintIDs(among: []).isEmpty)
        let many = Set((0..<2_000).map { _ in UUID() }).union(CatalogFixture.allPrints)
        #expect(try await store.existingPrintIDs(among: many) == CatalogFixture.allPrints)
    }
}

private final class BundleMarker {}

/// The catalog `pnpm ios:catalog` built with Node's SQLite, read here with the platform's
/// (design, Risks: on the simulator this proves the system SQLite has FTS5 and reads the
/// file). `pnpm ios:test` always builds it first; a bare `swift test` in a clone that has
/// not run `pnpm ios:catalog` skips this suite.
struct NodeBuiltCatalogTests {
    static let buildFolder = URL(filePath: #filePath)
        .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        .deletingLastPathComponent().deletingLastPathComponent()
        .appending(path: "Build", directoryHint: .isDirectory)
    static let isBuilt = FileManager.default.fileExists(atPath: buildFolder.appending(path: "catalog.sqlite").path)

    @Test(.enabled(if: isBuilt, "src/ios/Build has no catalog; run pnpm ios:catalog"))
    func opensChecksAndSearchesTheBuiltCatalog() async throws {
        let store = try CatalogStore(
            databaseURL: Self.buildFolder.appending(path: "catalog.sqlite"),
            manifestURL: Self.buildFolder.appending(path: "catalog-manifest.json"))
        #expect(store.manifest.counts.prints > 0)
        let hits = try await store.searchNames(prefix: "a", limit: 3)
        #expect(hits.count == 3)
        let hit = try #require(hits.first)
        let card = try #require(try await store.card(id: hit.oracleID))
        #expect(card.name == hit.name)
        #expect(!card.legalities.isEmpty)
        let prints = try await store.catalogPrints(oracleID: hit.oracleID)
        #expect(!prints.isEmpty)
        let ids = Set(prints.map(\.id))
        #expect(try await store.existingPrintIDs(among: ids.union([UUID()])) == ids)
    }
}
