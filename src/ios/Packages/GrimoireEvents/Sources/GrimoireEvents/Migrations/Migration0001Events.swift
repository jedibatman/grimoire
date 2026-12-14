// Migration 0001_events (design, Interfaces, `events.sqlite`): one row per usage event. A
// shipped migration never changes; a fix is a new migration.
import GRDB

enum Migration0001Events {
    static let migration = EventMigration(identifier: "0001_events") { db in
        try db.execute(sql: """
            CREATE TABLE events (
              seq            INTEGER PRIMARY KEY AUTOINCREMENT,
              id             TEXT NOT NULL UNIQUE CHECK (length(id) = 36),
              name           TEXT NOT NULL CHECK (length(name) BETWEEN 1 AND 64),
              occurred_at    TEXT NOT NULL,                     -- YYYY-MM-DDTHH:MM:SS.sssZ
              app_version    TEXT NOT NULL,
              session_id     TEXT NOT NULL CHECK (length(session_id) = 36),
              schema_version INTEGER NOT NULL CHECK (schema_version >= 1),
              payload        TEXT NOT NULL
                             CHECK (json_valid(payload) AND json_type(payload) = 'object' AND length(payload) <= 512)
            ) STRICT;

            CREATE INDEX events_occurred_at ON events (occurred_at);
            """)
    }
}
