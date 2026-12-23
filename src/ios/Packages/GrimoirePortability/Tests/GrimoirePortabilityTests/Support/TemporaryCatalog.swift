// A real catalog file that holds a list of prints, written with the bundled catalog's schema and
// stored as its builder stores them: set codes in lower case, names by Oracle card.
import Foundation
import GRDB
import GrimoireData
@testable import GrimoirePortability

struct TemporaryCatalog {
    /// Overlay rows fetched after this override the catalog.
    static let sourceUpdatedAt = "2026-11-27T10:06:22Z"

    let store: CatalogStore

    /// Writes the catalog into `folder`, under `name`.
    init(_ prints: some Collection<PrintFacts>, in folder: URL, name: String = "catalog", sha256: Character = "a") throws {
        let databaseURL = folder.appending(path: "\(name).sqlite"), manifestURL = folder.appending(path: "\(name)-manifest.json")
        let cards = Dictionary(grouping: prints, by: \.oracleID).sorted { CopyID.precedes($0.key, $1.key) }
        let setCodes = Set(prints.map { TextCase.lower($0.setCode) }).sorted()
        let queue = try DatabaseQueue(path: databaseURL.path(percentEncoded: false))
        try queue.write { db in
            try db.execute(sql: try CatalogStore.schemaSQL())
            for (key, value) in [
                "schema_version": "1", "legality_formats": "", "oracle_count": "\(cards.count)", "print_count": "\(prints.count)",
                "set_count": "\(setCodes.count)", "symbol_count": "0",
            ] {
                try db.execute(sql: "INSERT INTO catalog_info (key, value) VALUES (?, ?)", arguments: [key, value])
            }
            for code in setCodes {
                try db.execute(sql: "INSERT INTO sets (code, name, digital) VALUES (?, ?, 0)", arguments: [code, "Set \(code)"])
            }
            for (index, (oracleID, prints)) in cards.enumerated() {
                try db.execute(
                    sql: """
                        INSERT INTO oracle_cards (key, id, name, layout, colors, color_identity, keywords, legalities, reserved, print_count)
                        VALUES (?, ?, ?, 'normal', '', '', '[]', '', 0, ?)
                        """,
                    arguments: [index + 1, CopyID.text(oracleID), prints[0].oracleName, prints.count])
                for (face, name) in prints[0].faceNames.enumerated() {
                    try db.execute(
                        sql: "INSERT INTO oracle_faces (oracle_key, face_index, name) VALUES (?, ?, ?)", arguments: [index + 1, face, name])
                }
                for print in prints {
                    try db.execute(
                        sql: """
                            INSERT INTO prints (id, oracle_key, name, set_code, collector_number, lang, layout,
                              has_nonfoil, has_foil, has_etched, promo, digital, full_art)
                            VALUES (?, ?, ?, ?, ?, 'en', 'normal', ?, ?, ?, 0, 0, 0)
                            """,
                        arguments: [
                            CopyID.text(print.id), index + 1, print.name, TextCase.lower(print.setCode), print.collectorNumber,
                            print.finishes.contains(.nonfoil), print.finishes.contains(.foil), print.finishes.contains(.etched),
                        ])
                }
            }
        }
        try queue.close()
        let hash = String(repeating: sha256, count: 64)
        try Data("""
            {
              "builder_version": 1, "catalog_bytes": 4096, "catalog_sha256": "\(hash)",
              "counts": { "oracle_cards": \(cards.count), "prints": \(prints.count), "sets": \(setCodes.count), "symbols": 0 },
              "format": "grimoire-ios-catalog", "schema_sha256": "\(hash)", "schema_version": 1,
              "seed": {
                "cards_sha256": "\(hash)", "generated_at": "2026-12-04T17:54:50Z", "manifest_sha256": "\(hash)", "sets_sha256": "\(hash)",
                "source_updated_at": "\(Self.sourceUpdatedAt)", "symbology_sha256": "\(hash)"
              },
              "sqlite_version": "3.53.0"
            }
            """.utf8).write(to: manifestURL)
        store = try CatalogStore(databaseURL: databaseURL, manifestURL: manifestURL)
    }
}

/// Gives a print other finishes, as a catalog refresh does.
func refresh(_ print: UUID, finishes: [Finish], in db: Database) throws {
    try db.execute(
        sql: """
            INSERT OR REPLACE INTO catalog_print_overlay (print_id, status, fetched_at, has_nonfoil, has_foil, has_etched)
            VALUES (?, 'present', '2026-12-15T09:00:00Z', ?, ?, ?)
            """,
        arguments: [CopyID.text(print), finishes.contains(.nonfoil), finishes.contains(.foil), finishes.contains(.etched)])
}
