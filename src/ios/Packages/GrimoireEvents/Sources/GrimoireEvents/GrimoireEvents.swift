// A placeholder until this change's GrimoireEvents task adds the usage log.
import GRDB

enum GrimoireEventsStorage {
    static func sqliteVersion() throws -> String {
        try DatabaseQueue().read { database in
            try String.fetchOne(database, sql: "SELECT sqlite_version()") ?? ""
        }
    }
}
