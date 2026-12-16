// A small catalog written with CatalogStore.schemaSQL() and a manifest whose source date is
// 2026-11-27T10:06:22Z, plus an in-memory user database for overlay rows. Besides a few named
// prints it holds 1,200 generated ones, for reads that span several chunks. The cards are
// invented; none of their text is Scryfall's.
import Foundation
import GRDB
@testable import GrimoireData

struct OverlayFixture {
    static let sourceUpdatedAt = "2026-11-27T10:06:22Z"
    static let sourceDate = Timestamp.date(from: sourceUpdatedAt)!

    static let emberOracle = UUID(uuidString: "0b1b2c3d-0000-4000-8000-000000000001")!
    static let bulkOracle = UUID(uuidString: "0b1b2c3d-0000-4000-8000-000000000002")!
    /// Nonfoil and foil, all six prices, front and back images, released 2009.
    static let priced = UUID(uuidString: "2b1b2c3d-0000-4000-8000-000000000001")!
    /// No finish declared, no prices, no images, released 2001.
    static let undeclared = UUID(uuidString: "2b1b2c3d-0000-4000-8000-000000000002")!
    /// Foil only, released 2015.
    static let foilOnly = UUID(uuidString: "2b1b2c3d-0000-4000-8000-000000000003")!
    /// Etched only, released 2015, the larger id of the two 2015 prints.
    static let etchedOnly = UUID(uuidString: "2b1b2c3d-0000-4000-8000-000000000004")!
    /// A print id no catalog row has.
    static let absent = UUID(uuidString: "2b1b2c3d-0000-4000-8000-0000000000ff")!
    static let emberPrints = [priced, undeclared, foilOnly, etchedOnly]
    /// 1,200 prints of the bulk card, nonfoil, each priced at 0.01.
    static let bulk: [UUID] = (1...1_200).map { UUID(uuidString: String(format: "3b1b2c3d-0000-4000-8000-%012ld", $0))! }

    let folder: TemporaryFolder
    let catalog: CatalogStore
    let user: UserDatabase

    /// `sourceUpdatedAt` replaces the manifest's source date, for example with unreadable text.
    init(sourceUpdatedAt: String = OverlayFixture.sourceUpdatedAt) throws {
        folder = try TemporaryFolder()
        let databaseURL = folder.url.appending(path: "catalog.sqlite")
        let manifestURL = folder.url.appending(path: "catalog-manifest.json")
        let printCount = Self.emberPrints.count + Self.bulk.count
        let queue = try DatabaseQueue(path: databaseURL.path)
        try queue.write { db in
            try db.execute(sql: try CatalogStore.schemaSQL())
            try Self.insertRows(db, printCount: printCount)
        }
        try queue.close()
        let manifest = """
            {
              "builder_version": 1,
              "catalog_bytes": 4096,
              "catalog_sha256": "\(String(repeating: "a", count: 64))",
              "counts": { "oracle_cards": 2, "prints": \(printCount), "sets": 1, "symbols": 0 },
              "format": "grimoire-ios-catalog",
              "schema_sha256": "\(String(repeating: "b", count: 64))",
              "schema_version": 1,
              "seed": {
                "cards_sha256": "\(String(repeating: "c", count: 64))",
                "generated_at": "2026-12-04T17:54:50Z",
                "manifest_sha256": "\(String(repeating: "d", count: 64))",
                "sets_sha256": "\(String(repeating: "e", count: 64))",
                "source_updated_at": "\(sourceUpdatedAt)",
                "symbology_sha256": "\(String(repeating: "f", count: 64))"
              },
              "sqlite_version": "3.53.0"
            }

            """
        try Data(manifest.utf8).write(to: manifestURL)
        catalog = try CatalogStore(databaseURL: databaseURL, manifestURL: manifestURL)
        user = try UserDatabase.inMemory()
    }

    static func image(_ id: UUID, face: String = "front") -> String {
        let text = id.uuidString.lowercased()
        return "https://cards.scryfall.io/normal/\(face)/\(text.prefix(1))/\(text.dropFirst().prefix(1))/\(text).jpg?1700000000"
    }

    /// Writes a `present` overlay row with these values.
    func addPresent(
        _ printID: UUID, fetchedAt: String, finishes: (nonfoil: Int, foil: Int, etched: Int),
        prices: [String?] = [nil, nil, nil, nil, nil, nil], imageFront: String? = nil, imageBack: String? = nil
    ) async throws {
        try await user.writer.write { db in
            try db.execute(
                sql: """
                    INSERT INTO catalog_print_overlay (print_id, status, fetched_at, has_nonfoil, has_foil, has_etched,
                      price_usd, price_usd_foil, price_usd_etched, price_eur, price_eur_foil, price_tix,
                      image_status, image_front, image_back)
                    VALUES (?, 'present', ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, 'highres_scan', ?, ?)
                    """,
                arguments: [printID.uuidString.lowercased(), fetchedAt, finishes.nonfoil, finishes.foil, finishes.etched]
                    + StatementArguments(prices) + [imageFront, imageBack])
        }
    }

    /// Writes a `missing` overlay row.
    func addMissing(_ printID: UUID, fetchedAt: String) async throws {
        try await user.writer.write { db in
            try db.execute(
                sql: "INSERT INTO catalog_print_overlay (print_id, status, fetched_at) VALUES (?, 'missing', ?)",
                arguments: [printID.uuidString.lowercased(), fetchedAt])
        }
    }

    private static func insertRows(_ db: Database, printCount: Int) throws {
        try db.execute(sql: """
            INSERT INTO sets (code, name, set_type, released_at, parent_set_code, card_count, digital, icon_svg_uri) VALUES
              ('tst', 'Invented Test Set', 'core', '2009-07-17', NULL, 1204, 0, NULL);
            INSERT INTO oracle_cards (key, id, name, layout, mana_cost, mana_value, type_line, oracle_text, power, toughness,
                loyalty, defense, colors, color_identity, keywords, legalities, reserved, print_count) VALUES
              (1, '\(bulkOracle.uuidString.lowercased())', 'Bulk Pebble', 'normal', '{1}', 1.0, 'Artifact',
               'Invented.', NULL, NULL, NULL, NULL, '', '', '[]', 'LL', 0, 1200),
              (2, '\(emberOracle.uuidString.lowercased())', 'Ember Spark', 'normal', '{R}', 1.0, 'Instant',
               'Invented.', NULL, NULL, NULL, NULL, 'R', 'R', '[]', 'LL', 0, 4);
            """)
        let insert = """
            INSERT INTO prints (id, oracle_key, name, set_code, collector_number, lang, released_at, rarity, layout,
              artist, has_nonfoil, has_foil, has_etched, promo, digital, full_art, frame, border_color,
              price_usd, price_usd_foil, price_usd_etched, price_eur, price_eur_foil, price_tix,
              image_status, image_front, image_back)
            VALUES (?, ?, ?, 'tst', ?, 'en', ?, 'common', 'normal', 'An Invented Artist', ?, ?, ?, 0, 0, 0, '2015', 'black',
              ?, ?, ?, ?, ?, ?, ?, ?, ?)
            """
        let named: [(UUID, String, String, (Int, Int, Int), [String?], String?, String?)] = [
            (priced, "1", "2009-07-17", (1, 1, 0), ["1.00", "2.50", "3.75", "0.90", "2.10", "0.02"],
             image(priced), image(priced, face: "back")),
            (undeclared, "2", "2001-04-01", (0, 0, 0), [nil, nil, nil, nil, nil, nil], nil, nil),
            (foilOnly, "3", "2015-01-23", (0, 1, 0), [nil, "4.00", nil, nil, nil, nil], image(foilOnly), nil),
            (etchedOnly, "4", "2015-01-23", (0, 0, 1), [nil, nil, "5.00", nil, nil, nil], image(etchedOnly), nil),
        ]
        for (id, number, released, finishes, prices, front, back) in named {
            try db.execute(
                sql: insert,
                arguments: [id.uuidString.lowercased(), 2, "Ember Spark", number, released, finishes.0, finishes.1, finishes.2]
                    + StatementArguments(prices) + [front == nil ? nil : "highres_scan", front, back])
        }
        for (index, id) in bulk.enumerated() {
            try db.execute(
                sql: insert,
                arguments: [id.uuidString.lowercased(), 1, "Bulk Pebble", "b\(index + 1)", "2009-07-17", 1, 0, 0,
                            "0.01", nil, nil, nil, nil, nil, "missing", nil, nil])
        }
        let info: [(String, String)] = [
            ("builder_version", "1"),
            ("legality_formats", "commander,modern"),
            ("oracle_count", "2"),
            ("print_count", String(printCount)),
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
