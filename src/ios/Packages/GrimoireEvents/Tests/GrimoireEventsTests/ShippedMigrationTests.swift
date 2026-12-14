// A shipped migration never changes (design, Decisions 8 and 9): each events.sqlite
// migration's resulting schema is pinned here by its SHA-256. A failure here means a shipped
// migration was edited; put the edit back and add a new migration instead.
import CryptoKit
import Foundation
import GRDB
import Testing
@testable import GrimoireEvents

struct ShippedEventMigrationTests {
    /// Each shipped migration's identifier and the SHA-256 of the schema it creates.
    static let pinned: [(identifier: String, sha256: String)] = [
        ("0001_events", "cfe7df9a47d99215996a48f3cd5d373420b4f4c5a92740a956f94a71e488e339"),
    ]

    /// The SHA-256 of every schema object `migration` creates on an empty database: each
    /// object's type, name, table, and CREATE text as SQLite stores it, one per line.
    static func schemaHash(_ migration: EventMigration) throws -> String {
        let queue = try DatabaseQueue()
        let schema = try queue.write { db in
            try migration.migrate(db)
            return try Row.fetchAll(db, sql: """
                SELECT type, name, tbl_name, sql FROM sqlite_master
                WHERE name NOT LIKE 'sqlite_%' ORDER BY type, name
                """).map { row -> String in
                    [row["type"], row["name"], row["tbl_name"], row["sql"] ?? ""].joined(separator: "\u{1F}")
                }.joined(separator: "\n")
        }
        return SHA256.hash(data: Data(schema.utf8)).map { String(format: "%02x", $0) }.joined()
    }

    @Test(arguments: pinned.map(\.identifier))
    func aShippedMigrationsSchemaIsUnchanged(_ identifier: String) throws {
        let migration = try #require(EventLogMigrations.all.first { $0.identifier == identifier }, "\(identifier) is not registered")
        let expected = try #require(Self.pinned.first { $0.identifier == identifier }?.sha256)
        let actual = try Self.schemaHash(migration)
        #expect(
            actual == expected,
            "\(identifier) has shipped and must not change (its schema now hashes to \(actual)); revert the edit and add a new migration.")
    }
}
