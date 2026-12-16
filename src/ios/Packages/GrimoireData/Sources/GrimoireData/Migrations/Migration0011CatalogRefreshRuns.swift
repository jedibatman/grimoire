// Migration 0011_catalog_refresh_runs (change add-ios-catalog-and-collection, Decision 7):
// one row per refresh run, inserted when it starts and finished when it ends. A shipped
// migration never changes; a fix is a new one.
import GRDB

enum Migration0011CatalogRefreshRuns {
    static let migration = UserMigration(identifier: "0011_catalog_refresh_runs") { db in
        try db.execute(sql: """
            CREATE TABLE catalog_refresh_runs (
              id          INTEGER PRIMARY KEY AUTOINCREMENT,
              trigger     TEXT NOT NULL CHECK (trigger IN ('schedule', 'manual', 'view')),
              started_at  TEXT NOT NULL,
              finished_at TEXT,
              outcome     TEXT CHECK (outcome IS NULL OR outcome IN ('completed', 'offline', 'rate_limited', 'failed', 'interrupted')),
              requested   INTEGER NOT NULL DEFAULT 0 CHECK (requested >= 0),
              updated     INTEGER NOT NULL DEFAULT 0 CHECK (updated >= 0),
              not_found   INTEGER NOT NULL DEFAULT 0 CHECK (not_found >= 0),
              CHECK ((finished_at IS NULL) = (outcome IS NULL))
            ) STRICT;
            """)
    }
}
