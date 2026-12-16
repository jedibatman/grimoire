// A small catalog written with CatalogStore.schemaSQL(), whose prints cover every price
// combination valuation reads, with an EffectiveCatalog over it and an in-memory user
// database (task 6.1). The manifest's source date is 2026-11-27T10:06:22Z. The cards are
// invented; none of their text is Scryfall's.
import Foundation
import GRDB
import GrimoireData

struct CollectionCatalogFixture {
    static let sourceUpdatedAt = "2026-11-27T10:06:22Z"
    static let sourceDate = Timestamp.date(from: sourceUpdatedAt)!

    static let emberOracle = UUID(uuidString: "0c1b2c3d-0000-4000-8000-000000000001")!
    static let bulkOracle = UUID(uuidString: "0c1b2c3d-0000-4000-8000-000000000002")!

    /// All three finishes; USD 1.00, foil 2.50, etched 3.75.
    static let allPrices = UUID(uuidString: "4c1b2c3d-0000-4000-8000-000000000001")!
    /// All three finishes; USD 1.20 and etched 3.00, no foil price.
    static let foilMissing = UUID(uuidString: "4c1b2c3d-0000-4000-8000-000000000002")!
    /// All three finishes; USD 0.80 only.
    static let etchedAndFoilMissing = UUID(uuidString: "4c1b2c3d-0000-4000-8000-000000000003")!
    /// Nonfoil and foil; no USD price of any finish (EUR 0.90 only).
    static let noUSD = UUID(uuidString: "4c1b2c3d-0000-4000-8000-000000000004")!
    /// No finish declared; USD 2.00.
    static let noFinishes = UUID(uuidString: "4c1b2c3d-0000-4000-8000-000000000005")!
    /// Nonfoil only; USD 1.50.
    static let nonfoilOnly = UUID(uuidString: "4c1b2c3d-0000-4000-8000-000000000006")!
    /// Foil only; foil 4.00.
    static let foilOnly = UUID(uuidString: "4c1b2c3d-0000-4000-8000-000000000007")!
    /// Etched only; etched 5.00.
    static let etchedOnly = UUID(uuidString: "4c1b2c3d-0000-4000-8000-000000000008")!
    /// A print id no catalog row has.
    static let absent = UUID(uuidString: "4c1b2c3d-0000-4000-8000-0000000000ff")!

    static let namedPrints = [allPrices, foilMissing, etchedAndFoilMissing, noUSD, noFinishes, nonfoilOnly, foilOnly, etchedOnly]

    /// The `index`th (from 1) generated nonfoil print of the bulk card, priced at 0.01.
    static func bulkPrint(_ index: Int) -> UUID {
        UUID(uuidString: String(format: "5c1b2c3d-0000-4000-8000-%012ld", index))!
    }

    let folder: TemporaryFolder
    let catalog: CatalogStore
    let user: UserDatabase
    let effective: EffectiveCatalog

    /// `bulkPrints` adds that many generated prints of a second card, for scale tests.
    init(bulkPrints: Int = 0) throws {
        folder = try TemporaryFolder()
        let databaseURL = folder.url.appending(path: "catalog.sqlite")
        let manifestURL = folder.url.appending(path: "catalog-manifest.json")
        let printCount = Self.namedPrints.count + bulkPrints
        let oracleCount = bulkPrints > 0 ? 2 : 1
        let queue = try DatabaseQueue(path: databaseURL.path)
        try queue.write { db in
            try db.execute(sql: try CatalogStore.schemaSQL())
            try Self.insertRows(db, bulkPrints: bulkPrints)
        }
        try queue.close()
        let manifest = """
            {
              "builder_version": 1,
              "catalog_bytes": 4096,
              "catalog_sha256": "\(String(repeating: "a", count: 64))",
              "counts": { "oracle_cards": \(oracleCount), "prints": \(printCount), "sets": 1, "symbols": 0 },
              "format": "grimoire-ios-catalog",
              "schema_sha256": "\(String(repeating: "b", count: 64))",
              "schema_version": 1,
              "seed": {
                "cards_sha256": "\(String(repeating: "c", count: 64))",
                "generated_at": "2026-12-04T17:54:50Z",
                "manifest_sha256": "\(String(repeating: "d", count: 64))",
                "sets_sha256": "\(String(repeating: "e", count: 64))",
                "source_updated_at": "\(Self.sourceUpdatedAt)",
                "symbology_sha256": "\(String(repeating: "f", count: 64))"
              },
              "sqlite_version": "3.53.0"
            }

            """
        try Data(manifest.utf8).write(to: manifestURL)
        catalog = try CatalogStore(databaseURL: databaseURL, manifestURL: manifestURL)
        user = try UserDatabase.inMemory()
        effective = EffectiveCatalog(catalog: catalog, user: user)
    }

    /// An EffectiveCatalog over no catalog and this fixture's user database.
    var withoutCatalog: EffectiveCatalog { EffectiveCatalog(catalog: nil, user: user) }

    /// Writes a `present` overlay row fetched at `fetchedAt` with these USD prices and all three
    /// finishes, and notifies observers of the WITHOUT ROWID table, as CatalogRefresher does.
    func addOverlay(_ printID: UUID, fetchedAt: String, usd: String?, usdFoil: String?, usdEtched: String?) async throws {
        try await user.writer.write { db in
            try db.execute(
                sql: """
                    INSERT INTO catalog_print_overlay (print_id, status, fetched_at, has_nonfoil, has_foil, has_etched,
                      price_usd, price_usd_foil, price_usd_etched, price_eur, price_eur_foil, price_tix,
                      image_status, image_front, image_back)
                    VALUES (?, 'present', ?, 1, 1, 1, ?, ?, ?, NULL, NULL, NULL, 'missing', NULL, NULL)
                    """,
                arguments: [printID.uuidString.lowercased(), fetchedAt, usd, usdFoil, usdEtched])
            try db.notifyChanges(in: Table("catalog_print_overlay"))
        }
    }

    /// Inserts `copies` through the record, which stores them normalized.
    func insert(_ copies: [Copy]) async throws {
        try await user.writer.write { db in
            for copy in copies { try copy.insert(db) }
        }
    }

    private static func insertRows(_ db: Database, bulkPrints: Int) throws {
        try db.execute(sql: """
            INSERT INTO sets (code, name, set_type, released_at, parent_set_code, card_count, digital, icon_svg_uri) VALUES
              ('tst', 'Invented Test Set', 'core', '2009-07-17', NULL, \(namedPrints.count + bulkPrints), 0, NULL);
            INSERT INTO oracle_cards (key, id, name, layout, mana_cost, mana_value, type_line, oracle_text, power, toughness,
                loyalty, defense, colors, color_identity, keywords, legalities, reserved, print_count) VALUES
              (1, '\(emberOracle.uuidString.lowercased())', 'Ember Spark', 'normal', '{R}', 1.0, 'Instant',
               'Invented.', NULL, NULL, NULL, NULL, 'R', 'R', '[]', 'LL', 0, \(namedPrints.count));
            """)
        if bulkPrints > 0 {
            try db.execute(sql: """
                INSERT INTO oracle_cards (key, id, name, layout, mana_cost, mana_value, type_line, oracle_text, power, toughness,
                    loyalty, defense, colors, color_identity, keywords, legalities, reserved, print_count) VALUES
                  (2, '\(bulkOracle.uuidString.lowercased())', 'Bulk Pebble', 'normal', '{1}', 1.0, 'Artifact',
                   'Invented.', NULL, NULL, NULL, NULL, '', '', '[]', 'LL', 0, \(bulkPrints));
                """)
        }
        let insert = """
            INSERT INTO prints (id, oracle_key, name, set_code, collector_number, lang, released_at, rarity, layout,
              artist, has_nonfoil, has_foil, has_etched, promo, digital, full_art, frame, border_color,
              price_usd, price_usd_foil, price_usd_etched, price_eur, price_eur_foil, price_tix,
              image_status, image_front, image_back)
            VALUES (?, ?, ?, 'tst', ?, 'en', '2009-07-17', 'common', 'normal', 'An Invented Artist', ?, ?, ?, 0, 0, 0, '2015',
              'black', ?, ?, ?, ?, NULL, NULL, 'missing', NULL, NULL)
            """
        // id, collector number, finishes (nonfoil, foil, etched), USD, USD foil, USD etched, EUR.
        let named: [(UUID, String, (Int, Int, Int), [String?])] = [
            (allPrices, "1", (1, 1, 1), ["1.00", "2.50", "3.75", nil]),
            (foilMissing, "2", (1, 1, 1), ["1.20", nil, "3.00", nil]),
            (etchedAndFoilMissing, "3", (1, 1, 1), ["0.80", nil, nil, nil]),
            (noUSD, "4", (1, 1, 0), [nil, nil, nil, "0.90"]),
            (noFinishes, "5", (0, 0, 0), ["2.00", nil, nil, nil]),
            (nonfoilOnly, "6", (1, 0, 0), ["1.50", nil, nil, nil]),
            (foilOnly, "7", (0, 1, 0), [nil, "4.00", nil, nil]),
            (etchedOnly, "8", (0, 0, 1), [nil, nil, "5.00", nil]),
        ]
        for (id, number, finishes, prices) in named {
            try db.execute(
                sql: insert,
                arguments: [id.uuidString.lowercased(), 1, "Ember Spark", number, finishes.0, finishes.1, finishes.2]
                    + StatementArguments(prices))
        }
        for index in stride(from: 1, through: bulkPrints, by: 1) {
            try db.execute(
                sql: insert,
                arguments: [bulkPrint(index).uuidString.lowercased(), 2, "Bulk Pebble", "b\(index)", 1, 0, 0,
                            "0.01", nil, nil, nil])
        }
        let info: [(String, String)] = [
            ("builder_version", "1"),
            ("legality_formats", "commander,modern"),
            ("oracle_count", bulkPrints > 0 ? "2" : "1"),
            ("print_count", String(namedPrints.count + bulkPrints)),
            ("schema_version", "1"),
            ("seed_generated_at", "2026-12-04T17:54:50Z"),
            ("seed_manifest_sha256", String(repeating: "d", count: 64)),
            ("seed_source_updated_at", sourceUpdatedAt),
            ("set_count", "1"),
            ("symbol_count", "0"),
        ]
        for (key, value) in info {
            try db.execute(sql: "INSERT INTO catalog_info (key, value) VALUES (?, ?)", arguments: [key, value])
        }
    }
}

/// A folder under the temporary directory, removed when the value is released.
final class TemporaryFolder {
    let url: URL

    init() throws {
        url = FileManager.default.temporaryDirectory.appending(path: "GrimoireCollectionTests-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
    }

    deinit { try? FileManager.default.removeItem(at: url) }
}

/// A copy with test defaults: an MTG Ember Spark copy inserted at `inserted` seconds past the source date.
func makeCopy(
    _ id: String, game: String = "mtg", name: String = "Ember Spark", setCode: String? = "TST",
    collectorNumber: String? = "1", print: UUID? = CollectionCatalogFixture.allPrices, finish: Finish = .nonfoil,
    condition: Condition = .nearMint, notes: String? = nil, inserted: TimeInterval = 0
) -> Copy {
    let at = CollectionCatalogFixture.sourceDate.addingTimeInterval(inserted)
    return Copy(
        id: UUID(uuidString: id)!, game: game, name: name, setCode: setCode, collectorNumber: collectorNumber,
        catalogPrintID: print, finish: finish, condition: condition, notes: notes, insertedAt: at, updatedAt: at)
}

/// The id `00000000-0000-4000-8000-<n as 12 hex digits>`.
func copyID(_ n: Int) -> String {
    String(format: "00000000-0000-4000-8000-%012lx", n)
}
