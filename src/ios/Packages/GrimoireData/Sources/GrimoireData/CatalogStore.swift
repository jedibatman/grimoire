// The bundled catalog, catalog.sqlite (design, Decisions 4, 6, and 7): opened read-only
// with immutable=1, so nothing is ever written to it or beside it, and checked against
// catalog-manifest.json before any read.
import Foundation
import GRDB

public enum CatalogStoreError: Error, Equatable {
    case missing, unreadable, schemaMismatch(expected: Int, found: Int), manifestMismatch
}

public final class CatalogStore: Sendable {
    public static let schemaVersion = 1

    /// The bundled catalog-schema.sql, the one schema the catalog builder also executes.
    public static func schemaSQL() throws -> String {
        guard let url = Bundle.module.url(forResource: "catalog-schema", withExtension: "sql") else {
            throw CatalogStoreError.missing
        }
        return try String(contentsOf: url, encoding: .utf8)
    }

    /// The catalog the "Bundle Catalog" build phase copies to the bundle's root.
    public static func bundled(in bundle: Bundle = .main) throws -> CatalogStore {
        guard let databaseURL = bundle.url(forResource: "catalog", withExtension: "sqlite"),
              let manifestURL = bundle.url(forResource: "catalog-manifest", withExtension: "json")
        else { throw CatalogStoreError.missing }
        return try CatalogStore(databaseURL: databaseURL, manifestURL: manifestURL)
    }

    public let manifest: CatalogManifest
    private let queue: DatabaseQueue
    private let legalityFormats: [String]

    /// For change 3's queries.
    public var database: any DatabaseReader { queue }

    /// Opens the catalog read-only with `immutable=1`, then checks that its `user_version` is
    /// `schemaVersion` and that the manifest's schema version and four counts equal `catalog_info`'s.
    public init(databaseURL: URL, manifestURL: URL) throws {
        let files = FileManager.default
        guard files.fileExists(atPath: databaseURL.path), files.fileExists(atPath: manifestURL.path) else {
            throw CatalogStoreError.missing
        }
        let manifest: CatalogManifest
        do {
            manifest = try JSONDecoder().decode(CatalogManifest.self, from: Data(contentsOf: manifestURL))
        } catch {
            throw CatalogStoreError.unreadable
        }

        var configuration = Configuration()
        configuration.readonly = true
        let queue: DatabaseQueue
        let userVersion: Int
        do {
            queue = try DatabaseQueue(path: Self.immutableURI(databaseURL), configuration: configuration)
            userVersion = try queue.read { try Int.fetchOne($0, sql: "PRAGMA user_version") } ?? 0
        } catch {
            throw CatalogStoreError.unreadable
        }
        guard userVersion == Self.schemaVersion else {
            throw CatalogStoreError.schemaMismatch(expected: Self.schemaVersion, found: userVersion)
        }

        let info: [String: String]
        do {
            info = try queue.read { db in
                try Dictionary(
                    Row.fetchAll(db, sql: "SELECT key, value FROM catalog_info").map { ($0["key"] as String, $0["value"] as String) },
                    uniquingKeysWith: { _, last in last })
            }
        } catch {
            throw CatalogStoreError.unreadable
        }
        let expected: [(String, Int)] = [
            ("schema_version", manifest.schemaVersion),
            ("oracle_count", manifest.counts.oracleCards),
            ("print_count", manifest.counts.prints),
            ("set_count", manifest.counts.sets),
            ("symbol_count", manifest.counts.symbols),
        ]
        for (key, value) in expected where info[key].flatMap({ Int($0) }) != value {
            throw CatalogStoreError.manifestMismatch
        }

        self.manifest = manifest
        self.queue = queue
        legalityFormats = info["legality_formats"].map { $0.split(separator: ",").map(String.init) } ?? []
    }

    /// `file:<path>?immutable=1`: SQLite then takes no locks and writes no journal, WAL, or
    /// shared-memory file, and the connection cannot write. `UserDatabase` uses it too.
    static func immutableURI(_ url: URL) -> String {
        var components = URLComponents()
        components.scheme = "file"
        components.path = url.standardizedFileURL.path
        components.percentEncodedQuery = "immutable=1"
        return components.string ?? "file:\(url.path)?immutable=1"
    }

    // MARK: Reads

    public func card(id: UUID) async throws -> CatalogCard? {
        try await queue.read { [legalityFormats] db in
            guard let row = try Row.fetchOne(db, sql: "SELECT * FROM oracle_cards WHERE id = ?", arguments: [Self.text(id)])
            else { return nil }
            let faces = try Row.fetchAll(
                db, sql: "SELECT * FROM oracle_faces WHERE oracle_key = ? ORDER BY face_index", arguments: [row["key"] as Int64])
            return try Self.card(row, faces: faces, formats: legalityFormats)
        }
    }

    public func catalogPrint(id: UUID) async throws -> CatalogPrint? {
        try await queue.read { db in
            try Row.fetchOne(db, sql: "\(Self.printSelect) WHERE p.id = ?", arguments: [Self.text(id)]).map(Self.printRecord)
        }
    }

    /// The Oracle card's prints, newest `released_at` first, then by id.
    public func catalogPrints(oracleID: UUID) async throws -> [CatalogPrint] {
        try await queue.read { db in
            try Row.fetchAll(
                db,
                sql: """
                    \(Self.printSelect)
                    WHERE p.oracle_key = (SELECT key FROM oracle_cards WHERE id = ?)
                    ORDER BY p.released_at DESC, p.id
                    """,
                arguments: [Self.text(oracleID)]
            ).map(Self.printRecord)
        }
    }

    /// A set code as the catalog stores it: lower-cased by the web's table (`TextCase.lower`),
    /// never the system's case data.
    static func setCodeKey(_ code: String) -> String { TextCase.lower(code) }

    /// The prints with this set code, in any case, and exactly this collector number, by id.
    public func catalogPrints(setCode: String, collectorNumber: String) async throws -> [CatalogPrint] {
        try await queue.read { db in
            try Row.fetchAll(
                db,
                sql: "\(Self.printSelect) WHERE p.set_code = ? AND p.collector_number = ? ORDER BY p.id",
                arguments: [Self.setCodeKey(setCode), collectorNumber]
            ).map(Self.printRecord)
        }
    }

    public func set(code: String) async throws -> CatalogSet? {
        try await queue.read { db in
            try Row.fetchOne(db, sql: "SELECT * FROM sets WHERE code = ?", arguments: [Self.setCodeKey(code)]).map { row in
                CatalogSet(
                    code: row["code"], name: row["name"], setType: row["set_type"], releasedAt: row["released_at"],
                    parentSetCode: row["parent_set_code"], cardCount: row["card_count"], digital: row["digital"],
                    iconSVGURL: (row["icon_svg_uri"] as String?).flatMap(URL.init(string:)))
            }
        }
    }

    /// Oracle cards whose name has a word starting with each word of `prefix` that holds a
    /// letter or digit, through an FTS5 `MATCH` on the name column, in name order. Change 3
    /// adds ranking.
    public func searchNames(prefix: String, limit: Int) async throws -> [CatalogSearchHit] {
        // A NUL is stripped (FTS5 reads it as the end of the query). A word with no letter or
        // digit, such as the "//" of a split card's name, holds no token and would match nothing.
        let words = prefix.replacingOccurrences(of: "\u{0}", with: "")
            .split(whereSeparator: \.isWhitespace)
            .filter { $0.contains { $0.isLetter || $0.isNumber } }
        guard !words.isEmpty, limit > 0 else { return [] }
        // Each word is one quoted FTS5 string (quotes doubled), so no word is query syntax.
        let query = words
            .map { "name : \"\($0.replacingOccurrences(of: "\"", with: "\"\""))\"*" }
            .joined(separator: " AND ")
        return try await queue.read { db in
            try Row.fetchAll(db, sql: Self.searchNamesSQL, arguments: [query, limit]).map { row in
                CatalogSearchHit(oracleID: try Self.uuid(row["id"]), name: row["name"], typeLine: row["type_line"])
            }
        }
    }

    static let searchNamesSQL = """
        SELECT c.id, c.name, c.type_line
        FROM oracle_search JOIN oracle_cards c ON c.key = oracle_search.rowid
        WHERE oracle_search MATCH ?
        ORDER BY c.key
        LIMIT ?
        """

    /// The ids among `ids` that name a print in this catalog. A copy whose print id is not
    /// among them is unresolved; nothing stores that (design, Decision 8).
    public func existingPrintIDs(among ids: Set<UUID>) async throws -> Set<UUID> {
        guard !ids.isEmpty else { return [] }
        let texts = ids.map(Self.text)
        return try await queue.read { db in
            var found: Set<UUID> = []
            for start in stride(from: 0, to: texts.count, by: 500) {
                let chunk = Array(texts[start..<min(start + 500, texts.count)])
                let placeholders = Array(repeating: "?", count: chunk.count).joined(separator: ", ")
                for text in try String.fetchAll(
                    db, sql: "SELECT id FROM prints WHERE id IN (\(placeholders))", arguments: StatementArguments(chunk))
                {
                    found.insert(try Self.uuid(text))
                }
            }
            return found
        }
    }

    // MARK: Row decoding

    private static let printSelect = """
        SELECT p.*, o.id AS oracle_id, s.name AS set_name
        FROM prints p
        JOIN oracle_cards o ON o.key = p.oracle_key
        JOIN sets s ON s.code = p.set_code
        """

    private static func text(_ id: UUID) -> String { id.uuidString.lowercased() }

    private static func uuid(_ text: String?) throws -> UUID {
        guard let text, let id = UUID(uuidString: text) else { throw CatalogStoreError.unreadable }
        return id
    }

    private static func decimal(_ text: String?) -> Decimal? {
        text.flatMap { Decimal(string: $0, locale: Locale(identifier: "en_US_POSIX")) }
    }

    private static func printRecord(_ row: Row) throws -> CatalogPrint {
        let finishes: [Finish] = [
            (row["has_nonfoil"] as Bool) ? .nonfoil : nil,
            (row["has_foil"] as Bool) ? .foil : nil,
            (row["has_etched"] as Bool) ? .etched : nil,
        ].compactMap { $0 }
        return CatalogPrint(
            id: try uuid(row["id"]), oracleID: try uuid(row["oracle_id"]), name: row["name"],
            setCode: row["set_code"], setName: row["set_name"], collectorNumber: row["collector_number"], lang: row["lang"],
            releasedAt: row["released_at"], rarity: row["rarity"], layout: row["layout"], artist: row["artist"],
            availableFinishes: finishes,
            promo: row["promo"], digital: row["digital"], fullArt: row["full_art"], frame: row["frame"],
            borderColor: row["border_color"],
            prices: CatalogPrices(
                usd: decimal(row["price_usd"]), usdFoil: decimal(row["price_usd_foil"]),
                usdEtched: decimal(row["price_usd_etched"]), eur: decimal(row["price_eur"]),
                eurFoil: decimal(row["price_eur_foil"]), tix: decimal(row["price_tix"])),
            imageStatus: row["image_status"],
            imageFront: (row["image_front"] as String?).flatMap(URL.init(string:)),
            imageBack: (row["image_back"] as String?).flatMap(URL.init(string:)))
    }

    private static func card(_ row: Row, faces: [Row], formats: [String]) throws -> CatalogCard {
        let letters = Array((row["legalities"] as String).unicodeScalars)
        guard letters.count == formats.count else { throw CatalogStoreError.unreadable }
        var legalities: [String: Legality] = [:]
        for (format, letter) in zip(formats, letters) {
            switch letter {
            case "L": legalities[format] = .legal
            case "N": legalities[format] = .notLegal
            case "R": legalities[format] = .restricted
            case "B": legalities[format] = .banned
            default: throw CatalogStoreError.unreadable
            }
        }
        let keywords: [String]
        do {
            keywords = try JSONDecoder().decode([String].self, from: Data((row["keywords"] as String).utf8))
        } catch {
            throw CatalogStoreError.unreadable
        }
        return CatalogCard(
            id: try uuid(row["id"]), name: row["name"], layout: row["layout"],
            manaCost: row["mana_cost"], manaValue: row["mana_value"], typeLine: row["type_line"], oracleText: row["oracle_text"],
            power: row["power"], toughness: row["toughness"], loyalty: row["loyalty"], defense: row["defense"],
            colors: row["colors"], colorIdentity: row["color_identity"], keywords: keywords,
            legalities: legalities, reserved: row["reserved"], printCount: row["print_count"],
            faces: faces.map { face in
                CatalogFace(
                    index: face["face_index"], name: face["name"], manaCost: face["mana_cost"], typeLine: face["type_line"],
                    oracleText: face["oracle_text"], power: face["power"], toughness: face["toughness"],
                    loyalty: face["loyalty"], defense: face["defense"])
            })
    }
}
