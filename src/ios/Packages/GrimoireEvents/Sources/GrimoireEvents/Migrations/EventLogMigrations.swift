// The ordered list of events.sqlite migrations (design, Decision 9): identifiers 0001_events
// onward, each defined in its own file. Only GrimoireEvents adds to it.
import GRDB

/// One events.sqlite migration, identified as `NNNN_snake_name`.
struct EventMigration: Sendable {
    let identifier: String
    let migrate: @Sendable (Database) throws -> Void
}

enum EventLogMigrations {
    static let all: [EventMigration] = [
        Migration0001Events.migration,
    ]
}
