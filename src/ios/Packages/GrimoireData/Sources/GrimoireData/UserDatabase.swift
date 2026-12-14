// The user database, user.sqlite (design, Decisions 4 and 8): copies and app state in a
// WAL-mode DatabasePool, created and changed only by the append-only migrations in
// UserDatabaseMigrations.all. A store this build cannot read is refused, never erased.
import Foundation
import GRDB

/// One user database migration, identified as `NNNN_snake_name`.
public struct UserMigration: Sendable {
    public let identifier: String                            // "NNNN_snake_name"
    public let migrate: @Sendable (Database) throws -> Void
}

/// What reconciling with a bundled catalog found.
public struct CatalogReconcileResult: Sendable, Equatable {
    public let catalogChanged: Bool, firstInstall: Bool
    public let unresolvedCopies: Int          // copies whose catalog_print_id this catalog cannot resolve; none is changed
}

public enum UserDatabaseError: Error, Equatable {
    case newerSchema                          // DatabaseMigrator.hasBeenSuperseded: a migration this build does not know
    case unreadable                           // open or migration threw; the file is left as found
}

public final class UserDatabase: Sendable {
    public let writer: any DatabaseWriter

    private init(writer: any DatabaseWriter) {
        self.writer = writer
    }

    /// `Application Support/Grimoire/user.sqlite`; throws `UserDatabaseError`.
    public static func openDefault() throws -> UserDatabase {
        let folder: URL
        do {
            folder = try FileManager.default
                .url(for: .applicationSupportDirectory, in: .userDomainMask, appropriateFor: nil, create: true)
                .appending(path: "Grimoire", directoryHint: .isDirectory)
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        } catch {
            throw UserDatabaseError.unreadable
        }
        return try UserDatabase(url: folder.appending(path: "user.sqlite"))
    }

    /// Opens or creates the file at `url` and applies the migrations it lacks. Throws
    /// `UserDatabaseError.newerSchema` when the file holds a migration `migrations` does not
    /// name, and `.unreadable` when it cannot be opened or migrated.
    public init(url: URL, migrations: [UserMigration] = UserDatabaseMigrations.all) throws {
        let migrator = Self.migrator(for: migrations)
        if FileManager.default.fileExists(atPath: url.path) {
            // Check an existing file read-only, and rehearse its pending migrations on a copy
            // in memory: GRDB commits each migration on its own, so a failure partway through
            // the real file would leave it changed. A file this build refuses is never written.
            try Self.checkAndRehearse(url: url, migrator: migrator)
        }
        do {
            // A pool puts a new file in WAL mode before its first migration, so a crash partway
            // leaves an unfinished WAL transaction SQLite ignores, never a hot rollback journal
            // that the read-only check above could not roll back.
            let pool = try DatabasePool(path: url.path)
            do {
                try migrator.migrate(pool)
            } catch {
                try? pool.close()
                throw error
            }
            writer = pool
        } catch {
            // A new file whose migration failed is kept, not deleted: a second open at the same
            // moment could be using it. It holds no copy, and the next open rehearses what is
            // still pending. Every failure, transient ones (a locked file, a full disk)
            // included, is reported as .unreadable on purpose for now: the app shows the
            // collection as unavailable.
            throw UserDatabaseError.unreadable
        }
    }

    /// A database in memory with the migrations applied, for tests and UI tests.
    public static func inMemory(migrations: [UserMigration] = UserDatabaseMigrations.all) throws -> UserDatabase {
        do {
            let queue = try DatabaseQueue()
            try migrator(for: migrations).migrate(queue)
            return UserDatabase(writer: queue)
        } catch {
            throw UserDatabaseError.unreadable
        }
    }

    /// Compares the catalog's `catalog_sha256` with the one recorded in `app_state`. When they
    /// differ (or none is recorded), counts the copies whose `catalog_print_id` the catalog
    /// cannot resolve and records the new hash. It changes no copy: a print link is kept as
    /// written even when this catalog lacks the print (design, Decision 8).
    public func reconcile(with catalog: CatalogStore) async throws -> CatalogReconcileResult {
        let hash = catalog.manifest.catalogSHA256
        let recorded = try await writer.read { db in
            try String.fetchOne(db, sql: "SELECT value FROM app_state WHERE key = 'catalog_sha256'")
        }
        if recorded == hash {
            return CatalogReconcileResult(catalogChanged: false, firstInstall: false, unresolvedCopies: 0)
        }

        let links = try await writer.read { db in
            try String.fetchAll(db, sql: "SELECT catalog_print_id FROM copies WHERE catalog_print_id IS NOT NULL")
        }
        let existing = try await catalog.existingPrintIDs(among: Set(links.compactMap { UUID(uuidString: $0) }))
        let unresolved = links.count { link in UUID(uuidString: link).map { !existing.contains($0) } ?? true }

        try await writer.write { db in
            try db.execute(
                sql: "INSERT OR REPLACE INTO app_state (key, value) VALUES ('catalog_sha256', ?)", arguments: [hash])
        }
        return CatalogReconcileResult(catalogChanged: true, firstInstall: recorded == nil, unresolvedCopies: unresolved)
    }

    /// The migrator for `migrations`, in list order. `eraseDatabaseOnSchemaChange` is never
    /// set, in any configuration: Debug builds run on a phone with real data.
    static func migrator(for migrations: [UserMigration]) -> DatabaseMigrator {
        var migrator = DatabaseMigrator()
        for migration in migrations {
            let migrate = migration.migrate
            migrator.registerMigration(migration.identifier) { db in try migrate(db) }
        }
        return migrator
    }

    /// Throws `.newerSchema` when the file holds a migration `migrator` does not know, and
    /// `.unreadable` when it cannot be read or its pending migrations fail on a copy in memory.
    private static func checkAndRehearse(url: URL, migrator: DatabaseMigrator) throws {
        let opened: (queue: DatabaseQueue, superseded: Bool, complete: Bool)
        do {
            opened = try inspect(path: url.path, migrator: migrator)
        } catch {
            // A read-only connection cannot open a WAL store whose -wal and -shm files are gone.
            // With no -wal file there is no WAL content to miss, so read the file as immutable.
            guard !FileManager.default.fileExists(atPath: url.path + "-wal") else { throw UserDatabaseError.unreadable }
            do {
                opened = try inspect(path: CatalogStore.immutableURI(url), migrator: migrator)
            } catch {
                throw UserDatabaseError.unreadable
            }
        }
        defer { try? opened.queue.close() }
        if opened.superseded { throw UserDatabaseError.newerSchema }
        guard !opened.complete else { return }
        do {
            let rehearsal = try DatabaseQueue()
            try opened.queue.backup(to: rehearsal)
            try migrator.migrate(rehearsal)
        } catch {
            throw UserDatabaseError.unreadable
        }
    }

    /// Opens `path` read-only and reads the migration state; closes the connection on failure.
    private static func inspect(
        path: String, migrator: DatabaseMigrator
    ) throws -> (queue: DatabaseQueue, superseded: Bool, complete: Bool) {
        var configuration = Configuration()
        configuration.readonly = true
        let queue = try DatabaseQueue(path: path, configuration: configuration)
        do {
            let (superseded, complete) = try queue.read { db in
                (try migrator.hasBeenSuperseded(db), try migrator.hasCompletedMigrations(db))
            }
            return (queue, superseded, complete)
        } catch {
            try? queue.close()
            throw error
        }
    }
}
