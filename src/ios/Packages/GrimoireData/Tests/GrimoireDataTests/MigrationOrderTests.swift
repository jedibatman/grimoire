// User database migrations (design, Decision 8): identifier blocks per change rely on GRDB
// applying a migration registered before ones already applied, and a store this build
// cannot read is refused with its bytes left as they were.
import Foundation
import GRDB
import Synchronization
import Testing
@testable import GrimoireData

struct MigrationOrderTests {
    private static func tableMigration(_ identifier: String, table: String) -> UserMigration {
        UserMigration(identifier: identifier) { db in
            try db.execute(sql: "CREATE TABLE \(table) (value INTEGER NOT NULL) STRICT")
            try db.execute(sql: "INSERT INTO \(table) (value) VALUES (1)")
        }
    }

    @Test func aMigrationRegisteredBeforeAppliedOnesIsApplied() async throws {
        let folder = try TemporaryFolder()
        let url = folder.url.appending(path: "user.sqlite")
        let copies = UserDatabaseMigrations.all[0]
        let later = Self.tableMigration("0030_later_change", table: "later_change")
        let earlier = Self.tableMigration("0010_earlier_change", table: "earlier_change")

        do {
            let database = try UserDatabase(url: url, migrations: [copies, later])
            try await database.writer.write { try CopyFixture.copy().insert($0) }
            try database.writer.close()
        }
        let before = try await Self.contents(of: url, tables: ["copies", "later_change"])

        let database = try UserDatabase(url: url, migrations: [copies, earlier, later])
        let applied = try await database.writer.read {
            try String.fetchAll($0, sql: "SELECT identifier FROM grdb_migrations ORDER BY identifier")
        }
        #expect(applied == ["0001_copies", "0010_earlier_change", "0030_later_change"])
        let earlierRows = try await database.writer.read { try Int.fetchOne($0, sql: "SELECT count(*) FROM earlier_change") }
        #expect(earlierRows == 1)
        // Neither 0001 nor 0030 ran again: their rows are as they were.
        let after = try await database.writer.read { db in try ["copies", "later_change"].map { try tableValues(db, $0) } }
        #expect(after == before)
    }

    @Test func aStoreWithAnUnknownMigrationIsRefusedAndLeftUnchanged() async throws {
        let folder = try TemporaryFolder()
        let url = folder.url.appending(path: "user.sqlite")
        do {
            let newer = try UserDatabase(
                url: url, migrations: UserDatabaseMigrations.all + [Self.tableMigration("9990_newer_build", table: "newer")])
            try await newer.writer.write { try CopyFixture.copy().insert($0) }
            try newer.writer.close()
        }
        let before = try folder.snapshot()

        #expect(throws: UserDatabaseError.newerSchema) { try UserDatabase(url: url) }
        try #expect(folder.snapshot() == before)
    }

    @Test func aFileThatIsNotSQLiteIsRefusedAndLeftUnchanged() throws {
        let folder = try TemporaryFolder()
        let url = folder.url.appending(path: "user.sqlite")
        let bytes = Data(String(repeating: "This is not an SQLite database.\n", count: 256).utf8)
        try bytes.write(to: url)

        #expect(throws: UserDatabaseError.unreadable) { try UserDatabase(url: url) }
        #expect(try Data(contentsOf: url) == bytes)
        try #expect(folder.fileNames() == ["user.sqlite"])
    }

    @Test func aMigrationThatThrowsIsRefusedAndLeavesTheFileUnchanged() async throws {
        let folder = try TemporaryFolder()
        let url = folder.url.appending(path: "user.sqlite")
        do {
            let database = try UserDatabase(url: url, migrations: [UserDatabaseMigrations.all[0]])
            try await database.writer.write { try CopyFixture.copy().insert($0) }
            try database.writer.close()
        }
        let before = try folder.snapshot()
        let failing = UserMigration(identifier: "0002_failing") { db in
            try db.execute(sql: "CREATE TABLE half_done (value INTEGER) STRICT")
            try db.execute(sql: "INSERT INTO no_such_table VALUES (1)")
        }

        #expect(throws: UserDatabaseError.unreadable) {
            try UserDatabase(url: url, migrations: [UserDatabaseMigrations.all[0], failing])
        }
        try #expect(folder.snapshot() == before)
    }

    private static let failing = UserMigration(identifier: "0003_failing") { db in
        try db.execute(sql: "CREATE TABLE half_done (value INTEGER) STRICT")
        try db.execute(sql: "INSERT INTO no_such_table VALUES (1)")
    }

    @Test func aFailureAfterAnEarlierPendingMigrationLeavesTheFileUnchanged() async throws {
        // GRDB commits each migration on its own, so 0002 would land before 0003 fails.
        let folder = try TemporaryFolder()
        let url = folder.url.appending(path: "user.sqlite")
        do {
            let database = try UserDatabase(url: url, migrations: [UserDatabaseMigrations.all[0]])
            try await database.writer.write { try CopyFixture.copy().insert($0) }
            try database.writer.close()
        }
        let before = try folder.snapshot()

        #expect(throws: UserDatabaseError.unreadable) {
            try UserDatabase(url: url, migrations: UserDatabaseMigrations.all + [Self.failing])
        }
        try #expect(folder.snapshot() == before)
    }

    @Test func anEmptyFileWhoseMigrationFailsIsLeftEmpty() throws {
        let folder = try TemporaryFolder()
        let url = folder.url.appending(path: "user.sqlite")
        try Data().write(to: url)

        #expect(throws: UserDatabaseError.unreadable) {
            try UserDatabase(url: url, migrations: UserDatabaseMigrations.all + [Self.failing])
        }
        try #expect(folder.snapshot() == ["user.sqlite": Data()])
    }

    @Test func aNewFileWhoseMigrationFailsIsKeptWithNoDataAndOpensLater() async throws {
        // The file is not deleted: a second open at the same moment could be using it. It
        // holds no copy, and the next open rehearses its pending migrations.
        let folder = try TemporaryFolder()
        let url = folder.url.appending(path: "user.sqlite")

        #expect(throws: UserDatabaseError.unreadable) {
            try UserDatabase(url: url, migrations: UserDatabaseMigrations.all + [Self.failing])
        }
        #expect(FileManager.default.fileExists(atPath: url.path))

        let database = try UserDatabase(url: url)
        let copies = try await database.writer.read { try Int.fetchOne($0, sql: "SELECT count(*) FROM copies") }
        #expect(copies == 0)
        try database.writer.close()
    }

    private static func storeWithoutSidecars(_ folder: TemporaryFolder) async throws -> URL {
        let url = folder.url.appending(path: "user.sqlite")
        let database = try UserDatabase(url: url, migrations: [UserDatabaseMigrations.all[0]])
        try await database.writer.write { try CopyFixture.copy().insert($0) }
        try database.writer.close()
        for suffix in ["-wal", "-shm"] { try FileManager.default.removeItem(atPath: url.path + suffix) }
        try #require(folder.fileNames() == ["user.sqlite"])
        return url
    }

    @Test func aWALStoreWithoutItsSidecarsOpensWithNothingPending() async throws {
        let folder = try TemporaryFolder()
        let url = try await Self.storeWithoutSidecars(folder)
        let database = try UserDatabase(url: url, migrations: [UserDatabaseMigrations.all[0]])
        let copies = try await database.writer.read { try Copy.fetchAll($0) }
        #expect(copies == [CopyFixture.copy()])
        try database.writer.close()
    }

    @Test func aWALStoreWithoutItsSidecarsOpensWithAMigrationPending() async throws {
        let folder = try TemporaryFolder()
        let url = try await Self.storeWithoutSidecars(folder)
        let database = try UserDatabase(url: url)
        let copies = try await database.writer.read { try Copy.fetchAll($0) }
        #expect(copies == [CopyFixture.copy()])
        let applied = try await database.writer.read { try String.fetchAll($0, sql: "SELECT identifier FROM grdb_migrations") }
        #expect(Set(applied) == Set(UserDatabaseMigrations.all.map(\.identifier)))
        try database.writer.close()
    }

    @Test func aNonSQLiteFileWithoutSidecarsIsStillUnreadable() throws {
        let folder = try TemporaryFolder()
        let url = folder.url.appending(path: "user.sqlite")
        try Data(String(repeating: "Not a database.\n", count: 512).utf8).write(to: url)
        let before = try folder.snapshot()
        #expect(throws: UserDatabaseError.unreadable) { try UserDatabase(url: url) }
        try #expect(folder.snapshot() == before)
    }

    @Test func aNewFileIsInWALModeBeforeItsFirstMigration() throws {
        // A crash in a rollback-journal migration leaves a hot -journal that the read-only
        // check cannot roll back; a WAL file's unfinished transaction is simply ignored.
        let folder = try TemporaryFolder()
        let seen = Mutex<String?>(nil)
        let probe = UserMigration(identifier: "0001_probe") { db in
            let mode = try String.fetchOne(db, sql: "PRAGMA journal_mode")
            seen.withLock { $0 = mode }
        }
        let database = try UserDatabase(url: folder.url.appending(path: "user.sqlite"), migrations: [probe])
        try database.writer.close()
        #expect(seen.withLock { $0 } == "wal")
    }

    // Later changes append their own migrations to the list, so this holds only what every
    // later list keeps: this change's two first, then identifiers sorted and unique.
    @Test func theMigrationListStartsWithThisChangesTwoInIdentifierOrder() {
        let identifiers = UserDatabaseMigrations.all.map(\.identifier)
        #expect(Array(identifiers.prefix(2)) == ["0001_copies", "0002_app_state"])
        #expect(identifiers == identifiers.sorted())
        #expect(Set(identifiers).count == identifiers.count)
    }

    @Test func everyIdentifierIsFourDigitsAndASnakeCaseName() {
        let pattern = /^[0-9]{4}_[a-z][a-z0-9_]*$/
        for migration in UserDatabaseMigrations.all {
            #expect(migration.identifier.wholeMatch(of: pattern) != nil, "\(migration.identifier)")
        }
    }

    private static func contents(of url: URL, tables: [String]) async throws -> [[[DatabaseValue]]] {
        let queue = try DatabaseQueue(path: url.path)
        defer { try? queue.close() }
        return try await queue.read { db in try tables.map { try tableValues(db, $0) } }
    }
}

/// Every row of `table`, in row id order, as raw values: equal only when the rows are.
func tableValues(_ db: Database, _ table: String) throws -> [[DatabaseValue]] {
    try Row.fetchAll(db, sql: "SELECT * FROM \(table) ORDER BY rowid").map { Array($0.databaseValues) }
}

/// A folder under the temporary directory, removed when the value is released.
final class TemporaryFolder {
    let url: URL

    init() throws {
        url = FileManager.default.temporaryDirectory.appending(path: "GrimoireDataTests-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
    }

    deinit { try? FileManager.default.removeItem(at: url) }

    func fileNames() throws -> [String] {
        try FileManager.default.contentsOfDirectory(atPath: url.path).sorted()
    }

    /// Every file's bytes by name, except SQLite's `-shm` shared-memory index, which holds no
    /// data and which any connection, even a read-only one, may rewrite. The system SQLite
    /// keeps the `-wal` file after the last connection closes, so it is compared too.
    func snapshot() throws -> [String: Data] {
        var files: [String: Data] = [:]
        for name in try fileNames() where !name.hasSuffix("-shm") {
            files[name] = try Data(contentsOf: url.appending(path: name))
        }
        return files
    }
}
