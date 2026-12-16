// A shipped migration never changes (design, Decision 8): each one's resulting schema is
// pinned here by its SHA-256. A failure here means a shipped migration was edited; put the
// edit back and add a new migration, in your change's identifier block, instead.
import CryptoKit
import Foundation
import GRDB
import Testing
@testable import GrimoireData

struct ShippedMigrationTests {
    /// Each shipped migration's identifier and the SHA-256 of the schema it creates.
    static let pinned: [(identifier: String, sha256: String)] = [
        ("0001_copies", "bebeca0962e96253f87624c551aff6935dc1fb9a477a4974ad2a990628f90413"),
        ("0002_app_state", "e175699147d8888b1d0810676ce9f70da53092f4237504a5a212159f24fe34ee"),
        ("0010_catalog_print_overlay", "f8fcbd53f3cc07c3789d541c3c6764069265774d68d591e1160ebbd212bdc517"),
        ("0011_catalog_refresh_runs", "4b5e2f9bcb63297f1a2272a9c65615bb09724112e80c1c873dcd9acf24f9c3d2"),
        ("0012_recent_card_views", "3d73bfd3ac3715ee960ba1616eac9608055f8f8a71099fd20d1b24f56a9f21dd"),
    ]

    /// The SHA-256 of every schema object `migration` creates on an empty database: each
    /// object's type, name, table, and CREATE text as SQLite stores it, one per line.
    static func schemaHash(_ migration: UserMigration) throws -> String {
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
        let migration = try #require(UserDatabaseMigrations.all.first { $0.identifier == identifier }, "\(identifier) is not registered")
        let expected = try #require(Self.pinned.first { $0.identifier == identifier }?.sha256)
        let actual = try Self.schemaHash(migration)
        #expect(
            actual == expected,
            "\(identifier) has shipped and must not change (its schema now hashes to \(actual)); revert the edit and add a new migration in your change's identifier block.")
    }
}
