// The web account whose copy ids this phone holds (design, Decisions 13 and 16): at most one
// marker, a row of `app_state`. Its callers pass the `Database` of their own read or transaction.
import Foundation
import GRDB

enum FollowedAccount {
    static let key = "backup_account"

    /// The marker the phone follows, or nil while no row says so. A stored text that is no
    /// marker throws: read as none, it would let another account's ids into the collection.
    static func read(_ db: Database) throws -> UUID? {
        guard let text = try String.fetchOne(db, sql: "SELECT value FROM app_state WHERE key = ?", arguments: [key])
        else { return nil }
        guard let marker = CopyID.parse(text), marker != UUID(uuid: UUID_NULL), CopyID.text(marker) == text
        else { throw UnreadableStoredValue(column: key) }
        return marker
    }

    /// Follows `marker` from now on, or no account.
    static func write(_ marker: UUID?, in db: Database) throws {
        if let marker {
            try db.execute(
                sql: "INSERT OR REPLACE INTO app_state (key, value) VALUES (?, ?)", arguments: [key, CopyID.text(marker)])
        } else {
            try db.execute(sql: "DELETE FROM app_state WHERE key = ?", arguments: [key])
        }
    }
}
