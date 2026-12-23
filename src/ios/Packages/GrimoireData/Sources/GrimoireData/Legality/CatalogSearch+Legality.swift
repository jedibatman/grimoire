// When a card was first released for play (change improve-ios-card-detail, Decision 2), which
// decides whether the catalog's legality for it can be shown.
import Foundation
import GRDB

extension CatalogSearch {
    /// The earliest `released_at` among the card's prints that are not special (the search's own
    /// rule) and are released on or before `today` (`YYYY-MM-DD`, UTC); nil when none is.
    public func firstGameplayRelease(oracleID: UUID, today: String) async throws -> String? {
        try await catalog.database.read { db in
            try String.fetchOne(
                db,
                sql: """
                    SELECT min(p.released_at)
                    FROM oracle_cards c
                    JOIN prints p ON p.oracle_key = c.key
                    JOIN sets s ON s.code = p.set_code
                    WHERE c.id = :id AND p.released_at <= :today AND NOT \(Self.specialPrint)
                    """,
                arguments: ["id": oracleID.uuidString.lowercased(), "today": today, "whitespace": Self.whitespace])
        }
    }
}
