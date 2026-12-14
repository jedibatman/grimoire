// Migration 0002_app_state (design, Interfaces): app key-value state. This change uses
// one key, catalog_sha256. A shipped migration never changes; a fix is a new migration.
import GRDB

enum Migration0002AppState {
    static let migration = UserMigration(identifier: "0002_app_state") { db in
        try db.execute(sql: """
            CREATE TABLE app_state (
              key   TEXT PRIMARY KEY NOT NULL,
              value TEXT NOT NULL
            ) STRICT, WITHOUT ROWID;
            """)
    }
}
