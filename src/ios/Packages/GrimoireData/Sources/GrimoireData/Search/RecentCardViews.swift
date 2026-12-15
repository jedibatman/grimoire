// The Oracle cards viewed most recently (change add-ios-catalog-and-collection, migration
// 0012): the Search tab's idle list. A view upserts the card's row; then only the 20 newest
// rows are kept.
import Foundation
import GRDB

public final class RecentCardViews: Sendable {
    static let limit = 20

    private let user: UserDatabase
    private let now: @Sendable () -> Date

    public init(user: UserDatabase, now: @escaping @Sendable () -> Date = { Date() }) {
        self.user = user
        self.now = now
    }

    /// Records a view of the card now, moving it to the top, and deletes rows beyond the 20 newest.
    /// When now is not after the newest other view (the same whole second, or a clock set back),
    /// the view is stored one second after it, so the card still comes first.
    public func recordView(oracleID: UUID) async throws {
        let id = oracleID.uuidString.lowercased()
        let current = Timestamp.wholeSeconds(now())
        try await user.writer.write { db in
            var viewedAt = current
            if let newest = try String.fetchOne(
                db, sql: "SELECT max(viewed_at) FROM recent_card_views WHERE oracle_id <> ?", arguments: [id]
            ).flatMap(Timestamp.date(from:)), viewedAt <= newest {
                viewedAt = newest.addingTimeInterval(1)
            }
            try db.execute(
                sql: """
                    INSERT INTO recent_card_views (oracle_id, viewed_at) VALUES (?, ?)
                    ON CONFLICT (oracle_id) DO UPDATE SET viewed_at = excluded.viewed_at
                    """,
                arguments: [id, Timestamp.string(from: viewedAt)])
            try db.execute(
                sql: """
                    DELETE FROM recent_card_views WHERE oracle_id NOT IN (
                      SELECT oracle_id FROM recent_card_views ORDER BY viewed_at DESC, oracle_id DESC LIMIT ?)
                    """,
                arguments: [Self.limit])
        }
    }

    /// The viewed cards, newest first, at most 20. A row whose id is not a UUID is skipped.
    public func recent() async throws -> [UUID] {
        try await user.writer.read { db in
            try String.fetchAll(
                db, sql: "SELECT oracle_id FROM recent_card_views ORDER BY viewed_at DESC, oracle_id DESC LIMIT ?",
                arguments: [Self.limit]
            ).compactMap(UUID.init(uuidString:))
        }
    }
}
