// Migration 0012_recent_card_views (change add-ios-catalog-and-collection, Decision 20):
// the Oracle cards viewed most recently, at most 20 kept. A shipped migration never
// changes; a fix is a new one.
import GRDB

enum Migration0012RecentCardViews {
    static let migration = UserMigration(identifier: "0012_recent_card_views") { db in
        try db.execute(sql: """
            CREATE TABLE recent_card_views (
              oracle_id TEXT PRIMARY KEY NOT NULL
                        CHECK (length(oracle_id) = 36 AND oracle_id = lower(oracle_id)),
              viewed_at TEXT NOT NULL
            ) STRICT, WITHOUT ROWID;

            CREATE INDEX recent_card_views_viewed_at ON recent_card_views (viewed_at);
            """)
    }
}
