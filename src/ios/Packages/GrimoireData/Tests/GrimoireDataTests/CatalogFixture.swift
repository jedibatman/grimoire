// A small catalog written from the bundled catalog-schema.sql with a matching manifest, in
// a temporary folder. The cards are invented; none of their text is Scryfall's.
import Foundation
import GRDB
@testable import GrimoireData

struct CatalogFixture {
    static let emberSparkOracle = UUID(uuidString: "0a1b2c3d-0000-4000-8000-000000000001")!
    static let tidalWispOracle = UUID(uuidString: "0a1b2c3d-0000-4000-8000-000000000002")!
    static let lumenVaultOracle = UUID(uuidString: "0a1b2c3d-0000-4000-8000-000000000003")!
    /// Ember Spark in LEA (1993), with all six prices but foil, and nonfoil and etched finishes.
    static let emberSparkAlpha = UUID(uuidString: "1a1b2c3d-0000-4000-8000-000000000001")!
    /// Ember Spark in M10 (2009), the larger id of the two 2009 prints.
    static let emberSparkM10 = UUID(uuidString: "1a1b2c3d-0000-4000-8000-000000000003")!
    /// Ember Spark in M10 (2009), the smaller id of the two 2009 prints; no prices, no finishes.
    static let emberSparkPromo = UUID(uuidString: "1a1b2c3d-0000-4000-8000-000000000002")!
    static let tidalWispM10 = UUID(uuidString: "1a1b2c3d-0000-4000-8000-000000000004")!
    static let lumenVaultAlpha = UUID(uuidString: "1a1b2c3d-0000-4000-8000-000000000005")!
    static let allPrints: Set<UUID> = [emberSparkAlpha, emberSparkM10, emberSparkPromo, tidalWispM10, lumenVaultAlpha]

    struct Counts {
        var oracleCards = 3, prints = 5, sets = 2, symbols = 1
    }

    let folder: TemporaryFolder
    var databaseURL: URL { folder.url.appending(path: "catalog.sqlite") }
    var manifestURL: URL { folder.url.appending(path: "catalog-manifest.json") }

    /// Writes the catalog. `omitting` leaves prints out (and lowers the counts to match);
    /// `userVersion`, `manifestCounts`, and `manifestSchemaVersion` make a mismatched pair.
    init(
        catalogSHA256: String = String(repeating: "a", count: 64),
        omitting omitted: Set<UUID> = [],
        userVersion: Int = 1,
        manifestCounts: ((inout Counts) -> Void)? = nil,
        manifestSchemaVersion: Int = 1
    ) throws {
        folder = try TemporaryFolder()
        let kept = Self.prints.filter { !omitted.contains($0.id) }
        var counts = Counts(prints: kept.count)
        let queue = try DatabaseQueue(path: folder.url.appending(path: "catalog.sqlite").path)
        try queue.write { db in
            try db.execute(sql: try CatalogStore.schemaSQL())
            try Self.insertRows(db, prints: kept, counts: counts)
            try db.execute(sql: "PRAGMA user_version = \(userVersion)")
        }
        try queue.close()
        manifestCounts?(&counts)
        let manifest = """
            {
              "builder_version": 1,
              "catalog_bytes": 4096,
              "catalog_sha256": "\(catalogSHA256)",
              "counts": { "oracle_cards": \(counts.oracleCards), "prints": \(counts.prints), "sets": \(counts.sets), "symbols": \(counts.symbols) },
              "format": "grimoire-ios-catalog",
              "schema_sha256": "\(String(repeating: "b", count: 64))",
              "schema_version": \(manifestSchemaVersion),
              "seed": {
                "cards_sha256": "\(String(repeating: "c", count: 64))",
                "generated_at": "2026-12-04T17:54:50Z",
                "manifest_sha256": "\(String(repeating: "d", count: 64))",
                "sets_sha256": "\(String(repeating: "e", count: 64))",
                "source_updated_at": "2026-11-27T10:06:22Z",
                "symbology_sha256": "\(String(repeating: "f", count: 64))"
              },
              "sqlite_version": "3.53.0"
            }

            """
        try Data(manifest.utf8).write(to: folder.url.appending(path: "catalog-manifest.json"))
    }

    func open() throws -> CatalogStore {
        try CatalogStore(databaseURL: databaseURL, manifestURL: manifestURL)
    }

    private struct PrintRow {
        let id: UUID, oracleKey: Int, name: String, setCode: String, collectorNumber: String, releasedAt: String?
        let finishes: (nonfoil: Int, foil: Int, etched: Int)
        let prices: [String?]
        let imageFront: String?, imageBack: String?
    }

    private static func image(_ id: UUID, face: String = "front") -> String {
        let text = id.uuidString.lowercased()
        return "https://cards.scryfall.io/normal/\(face)/\(text.prefix(1))/\(text.dropFirst().prefix(1))/\(text).jpg?1700000000"
    }

    private static let prints: [PrintRow] = [
        PrintRow(
            id: emberSparkAlpha, oracleKey: 1, name: "Ember Spark", setCode: "lea", collectorNumber: "161",
            releasedAt: "1993-08-05", finishes: (1, 0, 1), prices: ["0.25", nil, "1.10", "0.20", nil, "0.01"],
            imageFront: image(emberSparkAlpha), imageBack: nil),
        PrintRow(
            id: emberSparkPromo, oracleKey: 1, name: "Ember Spark", setCode: "m10", collectorNumber: "146s",
            releasedAt: "2009-07-17", finishes: (0, 0, 0), prices: [nil, nil, nil, nil, nil, nil],
            imageFront: nil, imageBack: nil),
        PrintRow(
            id: emberSparkM10, oracleKey: 1, name: "Ember Spark", setCode: "m10", collectorNumber: "146",
            releasedAt: "2009-07-17", finishes: (1, 1, 0), prices: ["0.30", "2.50", nil, nil, nil, nil],
            imageFront: image(emberSparkM10), imageBack: nil),
        PrintRow(
            id: lumenVaultAlpha, oracleKey: 2, name: "Lúmen Vault", setCode: "lea", collectorNumber: "290",
            releasedAt: "1993-08-05", finishes: (1, 0, 0), prices: ["12.00", nil, nil, nil, nil, nil],
            imageFront: image(lumenVaultAlpha), imageBack: nil),
        PrintRow(
            id: tidalWispM10, oracleKey: 3, name: "Tidal Wisp // Deep Wisp", setCode: "m10", collectorNumber: "50",
            releasedAt: "2009-07-17", finishes: (1, 1, 0), prices: ["0.10", nil, nil, nil, nil, nil],
            imageFront: image(tidalWispM10), imageBack: image(tidalWispM10, face: "back")),
    ]

    private static func insertRows(_ db: Database, prints: [PrintRow], counts: Counts) throws {
        try db.execute(sql: """
            INSERT INTO sets (code, name, set_type, released_at, parent_set_code, card_count, digital, icon_svg_uri) VALUES
              ('lea', 'Invented Alpha', 'core', '1993-08-05', NULL, 295, 0, 'https://svgs.scryfall.io/sets/lea.svg'),
              ('m10', 'Invented Core 2010', 'core', '2009-07-17', NULL, 249, 0, NULL);
            INSERT INTO oracle_cards (key, id, name, layout, mana_cost, mana_value, type_line, oracle_text, power, toughness,
                loyalty, defense, colors, color_identity, keywords, legalities, reserved, print_count) VALUES
              (1, '\(emberSparkOracle.uuidString.lowercased())', 'Ember Spark', 'normal', '{R}', 1.0, 'Instant',
               'Ember Spark deals 2 damage to any target.', NULL, NULL, NULL, NULL, 'R', 'R', '[]', 'LBNR', 0, 3),
              (2, '\(lumenVaultOracle.uuidString.lowercased())', 'Lúmen Vault', 'normal', '{3}', 3.0, 'Artifact',
               'Tap: Add one mana of any colour.', NULL, NULL, NULL, NULL, '', '', '["Ward"]', 'LLLL', 1, 1),
              (3, '\(tidalWispOracle.uuidString.lowercased())', 'Tidal Wisp // Deep Wisp', 'transform', NULL, 2.0, NULL,
               NULL, NULL, NULL, NULL, NULL, 'U', 'U', '["Flying","Transform"]', 'NNNN', 0, 1);
            INSERT INTO oracle_faces (oracle_key, face_index, name, mana_cost, type_line, oracle_text, power, toughness,
                loyalty, defense) VALUES
              (3, 0, 'Tidal Wisp', '{1}{U}', 'Creature — Spirit', 'Flying', '1', '1', NULL, NULL),
              (3, 1, 'Deep Wisp', NULL, 'Creature — Spirit', 'Flying, ward 1', '3', '2', NULL, NULL);
            INSERT INTO symbols (symbol, english, svg_uri, represents_mana, mana_value) VALUES
              ('{R}', 'one red mana', 'https://svgs.scryfall.io/card-symbols/R.svg', 1, 1.0);
            INSERT INTO oracle_search (rowid, name, type_line, oracle_text) VALUES
              (1, 'Ember Spark', 'Instant', 'Ember Spark deals 2 damage to any target.'),
              (2, 'Lúmen Vault', 'Artifact', 'Tap: Add one mana of any colour.'),
              (3, 'Tidal Wisp // Deep Wisp', 'Creature — Spirit' || char(10) || 'Creature — Spirit', 'Flying' || char(10) || 'Flying, ward 1');
            """)
        for print in prints {
            try db.execute(
                sql: """
                    INSERT INTO prints (id, oracle_key, name, set_code, collector_number, lang, released_at, rarity, layout,
                      artist, has_nonfoil, has_foil, has_etched, promo, digital, full_art, frame, border_color,
                      price_usd, price_usd_foil, price_usd_etched, price_eur, price_eur_foil, price_tix,
                      image_status, image_front, image_back)
                    VALUES (?, ?, ?, ?, ?, 'en', ?, 'common', ?, 'An Invented Artist', ?, ?, ?, 0, 0, 0, '2015', 'black',
                      ?, ?, ?, ?, ?, ?, 'highres_scan', ?, ?)
                    """,
                arguments: [
                    print.id.uuidString.lowercased(), print.oracleKey, print.name, print.setCode, print.collectorNumber,
                    print.releasedAt, print.oracleKey == 3 ? "transform" : "normal",
                    print.finishes.nonfoil, print.finishes.foil, print.finishes.etched,
                ] + StatementArguments(print.prices) + [print.imageFront, print.imageBack])
        }
        let info: [(String, String)] = [
            ("builder_version", "1"),
            ("legality_formats", "commander,modern,pauper,vintage"),
            ("oracle_count", String(counts.oracleCards)),
            ("print_count", String(counts.prints)),
            ("schema_version", "1"),
            ("seed_generated_at", "2026-12-04T17:54:50Z"),
            ("seed_manifest_sha256", String(repeating: "d", count: 64)),
            ("seed_source_updated_at", "2026-11-27T10:06:22Z"),
            ("set_count", String(counts.sets)),
            ("symbol_count", String(counts.symbols)),
        ]
        for (key, value) in info {
            try db.execute(sql: "INSERT INTO catalog_info (key, value) VALUES (?, ?)", arguments: [key, value])
        }
    }
}
