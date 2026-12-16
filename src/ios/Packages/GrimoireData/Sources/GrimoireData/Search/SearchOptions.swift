// The search filter options and set-and-number lookup (change add-ios-catalog-and-collection,
// Decisions 3 and 4), with the web's FilterOptionProductRule: rarities common, uncommon,
// rare, mythic, special, then the rest in binary order; types are the capitalized ASCII
// words before the first em dash between whitespace, distinct and in binary order.
import Foundation
import GRDB

extension CatalogSearch {
    /// The prints whose set code is the text's first word, in any case, and whose collector
    /// number is the rest, as `"m10 146"`; empty when the text has no second word.
    public func printsBySetAndNumber(_ text: String) async throws -> [CatalogPrint] {
        let parts = text.trimmingCharacters(in: .whitespacesAndNewlines)
            .split(maxSplits: 1, whereSeparator: \.isWhitespace)
        guard parts.count == 2 else { return [] }
        let number = parts[1].trimmingCharacters(in: .whitespacesAndNewlines)
        guard !number.isEmpty else { return [] }
        return try await catalog.catalogPrints(setCode: String(parts[0]), collectorNumber: number)
    }

    /// The sets that hold at least one print, as the web's filter options: undated sets first
    /// (PostgreSQL's default for a descending order), then newest `released_at` first, then by code.
    public func setOptions() async throws -> [CatalogSet] {
        try await catalog.database.read { db in
            try Row.fetchAll(
                db,
                sql: """
                    SELECT * FROM sets s
                    WHERE EXISTS (SELECT 1 FROM prints p WHERE p.set_code = s.code)
                    ORDER BY s.released_at IS NULL DESC, s.released_at DESC, s.code
                    """
            ).map { row in
                CatalogSet(
                    code: row["code"], name: row["name"], setType: row["set_type"], releasedAt: row["released_at"],
                    parentSetCode: row["parent_set_code"], cardCount: row["card_count"], digital: row["digital"],
                    iconSVGURL: (row["icon_svg_uri"] as String?).flatMap(URL.init(string:)))
            }
        }
    }

    /// The prints' rarities in the web's order.
    public func rarityOptions() async throws -> [String] {
        let rarities = try await catalog.database.read { db in
            try String.fetchAll(db, sql: "SELECT DISTINCT rarity FROM prints WHERE rarity IS NOT NULL")
        }
        return SearchOptions.sortRarities(rarities)
    }

    /// The web's top-level types of the type lines of every Oracle card whose layout is not
    /// `art_series` (the web's `FilterTypeLinesSql`), read once and kept in memory.
    public func typeOptions() async throws -> [String] {
        if let cached = typeOptionsCache.withLock({ $0 }) { return cached }
        let typeLines = try await catalog.database.read { db in
            try String?.fetchAll(db, sql: "SELECT type_line FROM oracle_cards WHERE layout <> 'art_series'")
        }
        let types = SearchOptions.topLevelTypes(typeLines)
        typeOptionsCache.withLock { $0 = types }
        return types
    }

    /// Each symbol, as `{R}`, with its English text.
    public func symbols() async throws -> [String: String] {
        try await catalog.database.read { db in
            try Dictionary(
                Row.fetchAll(db, sql: "SELECT symbol, english FROM symbols").map { ($0["symbol"] as String, $0["english"] as String) },
                uniquingKeysWith: { _, last in last })
        }
    }
}

enum SearchOptions {
    /// common, uncommon, rare, mythic, special, then the rest in binary order; distinct.
    static func sortRarities(_ rarities: [String]) -> [String] {
        func bucket(_ rarity: String) -> Int {
            switch rarity {
            case "common": 0
            case "uncommon": 1
            case "rare": 2
            case "mythic": 3
            case "special": 4
            default: 5
            }
        }
        return Set(rarities).sorted { left, right in
            let (leftBucket, rightBucket) = (bucket(left), bucket(right))
            return leftBucket != rightBucket ? leftBucket < rightBucket : left.utf8.lexicographicallyPrecedes(right.utf8)
        }
    }

    /// The top-level types of every type line, distinct and in binary order.
    static func topLevelTypes(_ typeLines: [String?]) -> [String] {
        Set(typeLines.flatMap { typesOf($0) }).sorted { $0.utf8.lexicographicallyPrecedes($1.utf8) }
    }

    /// The words of the type line before its first em dash with ASCII whitespace on both sides,
    /// split on ASCII whitespace, that are an ASCII capital letter followed by ASCII small letters.
    static func typesOf(_ typeLine: String?) -> [String] {
        guard let typeLine else { return [] }
        let scalars = Array(typeLine.unicodeScalars)
        var end = scalars.count
        for index in scalars.indices where scalars[index] == "\u{2014}" {
            if index > 0, index + 1 < scalars.count, isASCIIWhitespace(scalars[index - 1]), isASCIIWhitespace(scalars[index + 1]) {
                end = index
                break
            }
        }
        return scalars[..<end]
            .split(whereSeparator: isASCIIWhitespace)
            .filter(isTopLevelWord)
            .map { String(String.UnicodeScalarView($0)) }
    }

    private static func isASCIIWhitespace(_ scalar: Unicode.Scalar) -> Bool {
        [" ", "\t", "\n", "\u{B}", "\u{C}", "\r"].contains(scalar)
    }

    private static func isTopLevelWord(_ word: ArraySlice<Unicode.Scalar>) -> Bool {
        guard word.count >= 2, let first = word.first, ("A"..."Z").contains(first) else { return false }
        return word.dropFirst().allSatisfy { ("a"..."z").contains($0) }
    }
}
