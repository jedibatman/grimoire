// Offline catalog search (change add-ios-catalog-and-collection, Decisions 3 and 4): card
// and face names only, as the web, through the name column of `oracle_search` and a LIKE
// substring match on `oracle_cards.name`; one row per Oracle card, ranked in tiers, with the
// web's print-aware filters and a representative print that is never special.
import Foundation
import GRDB
import Synchronization

/// The search filters: a set, rarities, colour identity letters (W, U, B, R, G, C), and card types.
public struct CatalogSearchFilters: Sendable, Equatable {
    public var setCode: String?; public var rarities: Set<String>
    public var colors: Set<String>; public var types: [String]

    public init(setCode: String? = nil, rarities: Set<String> = [], colors: Set<String> = [], types: [String] = []) {
        self.setCode = setCode
        self.rarities = rarities
        self.colors = colors
        self.types = types
    }

    /// The number of selected values: the set, each rarity, each colour, and each type.
    public var count: Int { (setCode == nil ? 0 : 1) + rarities.count + colors.count + types.count }
}

/// One Oracle card found.
public struct CatalogSearchRow: Sendable, Equatable, Identifiable {
    public var id: UUID { oracleID }
    public let oracleID: UUID, name: String, manaCost: String?, typeLine: String?
    public let printCount: Int, representativePrintID: UUID
}

/// One page of results.
public struct CatalogSearchPage: Sendable, Equatable {
    public let rows: [CatalogSearchRow], hasMore: Bool, substringOnlyCount: Int   // rows in tier 3 on this page
}

public final class CatalogSearch: Sendable {
    let catalog: CatalogStore
    /// `typeOptions()`, once read.
    let typeOptionsCache = Mutex<[String]?>(nil)

    public init(catalog: CatalogStore) {
        self.catalog = catalog
    }

    /// A page of Oracle cards. With text, the cards whose name has a word starting with each
    /// word of the text, and, from 3 code points, whose name contains the text; ranked by tier
    /// (0 the exact name, 1 a name starting with the text, 2 other prefix matches by full-text
    /// rank, 3 substring-only matches), then by name in binary order, then by key. With no text
    /// and at least one filter, every card that passes the filters, by name. Text of 1 code
    /// point, text holding a U+0000, or no text and no filter, gives no rows.
    public func search(text: String, filters: CatalogSearchFilters, limit: Int = 50, offset: Int = 0) async throws
        -> CatalogSearchPage
    {
        let query = SearchQuery(text)
        let empty = CatalogSearchPage(rows: [], hasMore: false, substringOnlyCount: 0)
        guard limit > 0, query.isStorable else { return empty }
        if query.isEmpty {
            guard filters.count > 0 else { return empty }
        } else {
            guard query.isSearchable else { return empty }
        }
        // `C` means an empty colour identity, so `C` with a colour matches nothing.
        if filters.colors.contains("C") && filters.colors.count > 1 { return empty }
        guard let statement = Self.statement(query: query, filters: filters, today: Self.today(), limit: limit + 1,
                                             offset: max(offset, 0))
        else { return empty }

        let rows = try await catalog.database.read { db in
            try Row.fetchAll(db, sql: statement.sql, arguments: statement.arguments).map { row in
                (row: try CatalogSearchRow(
                    oracleID: Self.uuid(row["id"]), name: row["name"], manaCost: row["mana_cost"], typeLine: row["type_line"],
                    printCount: row["print_count"], representativePrintID: Self.uuid(row["representative"])),
                 tier: row["tier"] as Int)
            }
        }
        let page = rows.prefix(limit)
        return CatalogSearchPage(
            rows: page.map(\.row), hasMore: rows.count > limit, substringOnlyCount: page.count { $0.tier == 3 })
    }

    // MARK: SQL

    /// The Unicode `White_Space` characters, the web's blank-text trim set.
    static let whitespace = "\u{9}\u{A}\u{B}\u{C}\u{D}\u{20}\u{85}\u{A0}\u{1680}\u{2000}\u{2001}\u{2002}\u{2003}\u{2004}"
        + "\u{2005}\u{2006}\u{2007}\u{2008}\u{2009}\u{200A}\u{2028}\u{2029}\u{202F}\u{205F}\u{3000}"

    /// The web's special-print rule for print `p` of card `c` in set `s`: set type `art_series`
    /// or `memorabilia`, layout `art_series`, a set name containing "art series" in any case,
    /// or a blank type line, Oracle text, and mana cost with layout `art_series` or `token`.
    static let specialPrint = """
        (coalesce(s.set_type, '') IN ('art_series', 'memorabilia')
          OR p.layout = 'art_series'
          OR instr(lower(s.name), 'art series') > 0
          OR (p.layout IN ('art_series', 'token')
              AND trim(coalesce(c.type_line, ''), :whitespace) = ''
              AND trim(coalesce(c.oracle_text, ''), :whitespace) = ''
              AND trim(coalesce(c.mana_cost, ''), :whitespace) = ''))
        """

    /// The query and its named arguments; nil when the text can match nothing.
    static func statement(query: SearchQuery, filters: CatalogSearchFilters, today: String, limit: Int, offset: Int)
        -> (sql: String, arguments: StatementArguments)?
    {
        var arguments: [String: (any DatabaseValueConvertible)?] = [
            "whitespace": whitespace, "today": today, "limit": limit, "offset": offset,
        ]

        // The matched cards, each with its full-text rank and whether it matched only as a substring.
        let matched: String
        let tier: String
        if query.isEmpty {
            matched = "SELECT key, NULL AS score, 0 AS substring_only FROM oracle_cards"
            tier = "0"
        } else {
            var parts: [String] = []
            if let prefixMatch = query.prefixMatch {
                arguments["match"] = prefixMatch
                parts.append("SELECT key, score, 0 AS substring_only FROM prefix")
            }
            if query.matchesSubstrings {
                arguments["contains"] = query.containsPattern
                parts.append("""
                    SELECT key, NULL AS score, 1 AS substring_only FROM oracle_cards
                    WHERE name LIKE :contains ESCAPE '\\'\(query.prefixMatch == nil ? "" : " AND key NOT IN (SELECT key FROM prefix)")
                    """)
            }
            guard !parts.isEmpty else { return nil }
            let prefix = query.prefixMatch == nil ? "" : """
                prefix AS MATERIALIZED (
                  SELECT rowid AS key, bm25(oracle_search, 1.0, 0.0, 0.0) AS score
                  FROM oracle_search WHERE oracle_search MATCH :match
                ),
                """
            matched = "WITH \(prefix) matched AS (\(parts.joined(separator: " UNION ALL "))) SELECT * FROM matched"
            arguments["text"] = query.text
            arguments["startsWith"] = query.startsWithPattern
            tier = """
                CASE WHEN m.substring_only THEN 3
                     WHEN c.name = :text COLLATE NOCASE THEN 0
                     WHEN c.name LIKE :startsWith ESCAPE '\\' THEN 1
                     ELSE 2 END
                """
        }

        // Card-level filters: colour identity and card type.
        var cardFilters: [String] = []
        if filters.colors == ["C"] {
            cardFilters.append("c.color_identity = ''")
        } else {
            for (index, color) in filters.colors.sorted().enumerated() {
                arguments["color\(index)"] = color
                cardFilters.append("instr(c.color_identity, :color\(index)) > 0")
            }
        }
        if !filters.types.isEmpty {
            let terms = filters.types.enumerated().map { index, type in
                arguments["type\(index)"] = "%\(SearchQuery.escapeLike(type))%"
                return "c.type_line LIKE :type\(index) ESCAPE '\\'"
            }
            cardFilters.append("(\(terms.joined(separator: " OR ")))")
        }

        // Print-level filters, which one print must satisfy together.
        var printFilters: [String] = []
        if let setCode = filters.setCode {
            arguments["set"] = TextCase.lower(setCode)
            printFilters.append("p.set_code = :set")
        }
        if !filters.rarities.isEmpty {
            let names = filters.rarities.sorted().enumerated().map { index, rarity in
                arguments["rarity\(index)"] = rarity
                return ":rarity\(index)"
            }
            printFilters.append("p.rarity IN (\(names.joined(separator: ", ")))")
        }

        // The page's cards are chosen and ordered first, by whether a print that is not special
        // passes the print filters; the representative is then found only for those cards. With
        // no text every card is a candidate, so the qualifying cards are read in one pass over
        // the prints; with text the few matched cards are each probed.
        let printConditions = "NOT \(specialPrint)\(printFilters.map { " AND \($0)" }.joined())"
        let qualifies = query.isEmpty
            ? """
                c.key IN (SELECT p.oracle_key FROM prints p JOIN sets s ON s.code = p.set_code
                          JOIN oracle_cards c ON c.key = p.oracle_key WHERE \(printConditions))
                """
            : """
                EXISTS (SELECT 1 FROM prints p JOIN sets s ON s.code = p.set_code
                        WHERE p.oracle_key = c.key AND \(printConditions))
                """
        let order = "ORDER BY tier, CASE WHEN tier = 2 THEN score END, name, key"
        let sql = """
            SELECT id, name, mana_cost, type_line, print_count, tier,
              (SELECT p.id FROM prints p JOIN sets s ON s.code = p.set_code
               WHERE p.oracle_key = c.key AND \(printConditions)
               ORDER BY (p.released_at IS NOT NULL AND p.released_at <= :today) DESC, p.released_at DESC, p.id
               LIMIT 1) AS representative
            FROM (
              SELECT * FROM (
                SELECT c.key, c.id, c.name, c.mana_cost, c.type_line, c.oracle_text, c.print_count, m.score,
                  \(tier) AS tier
                FROM (\(matched)) m JOIN oracle_cards c ON c.key = m.key
                WHERE \((cardFilters + [qualifies]).joined(separator: " AND "))
              )
              \(order)
              LIMIT :limit OFFSET :offset
            ) c
            \(order)
            """
        return (sql, StatementArguments(arguments))
    }

    /// Today's date in UTC, `YYYY-MM-DD`: a print released on or before it is released.
    static func today(_ now: Date = Date()) -> String {
        String(Timestamp.string(from: now).prefix(10))
    }

    static func uuid(_ text: String?) throws -> UUID {
        guard let text, let id = UUID(uuidString: text) else { throw CatalogStoreError.unreadable }
        return id
    }
}
