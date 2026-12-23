// A phone's collection for the import tests: a user database in a file, as on the device, with
// the service over it.
import Foundation
import GRDB
import GrimoireCollection
import GrimoireData
import Synchronization
import Testing
@testable import GrimoirePortability

struct TestPhone: Sendable {
    let user: UserDatabase, service: CollectionPortability, safetyBackups: URL

    /// The prints come from the backup fixtures' catalog unless `catalog` gives others.
    init(
        _ folder: URL, catalog: (any PrintCatalog)? = nil, now: @escaping @Sendable () -> Date = { TestPhone.now },
        newID: @escaping @Sendable () -> UUID = { UUID() }
    ) throws {
        let prints: any PrintCatalog = try catalog ?? FixturePrintCatalog(folder: BackupContract.folder)
        try self.init(folder, store: nil, now: now, newID: newID) { _ in prints }
    }

    /// The prints come from the catalog file `store`, with this phone's own overlay, for the
    /// imports and for the collection's adds. `prints` can stand in front of the former.
    init(
        _ folder: URL, store: CatalogStore?, now: @escaping @Sendable () -> Date = { TestPhone.now },
        newID: @escaping @Sendable () -> UUID = { UUID() }, prints: (EffectivePrintCatalog) -> any PrintCatalog = { $0 }
    ) throws {
        user = try UserDatabase(url: folder.appending(path: "user.sqlite"))
        safetyBackups = folder.appending(path: "Documents/Safety Backups", directoryHint: .isDirectory)
        let catalog = EffectiveCatalog(catalog: store, user: user)
        service = CollectionPortability(
            user: user, catalog: prints(EffectivePrintCatalog(catalog)),
            collection: CollectionService(user: user, catalog: catalog, now: now, newID: newID),
            safetyBackupDirectory: safetyBackups, exportDirectory: folder.appending(path: "Exports", directoryHint: .isDirectory),
            now: now, newID: newID)
    }

    /// 2026-12-08T10:15:30.5Z
    static let now = Date(timeIntervalSince1970: 1_796_724_930.5)
    static let marker = UUID(uuidString: "34c20e5a-40f3-57e0-a0e4-35661196b308")!
    static let otherMarker = UUID(uuidString: "3b1d2b13-2bd2-5ff1-a617-f0965d150e2c")!

    // The collection

    func store(_ copies: [Copy], following marker: UUID?) throws {
        try user.writer.write { db in
            for copy in copies { try copy.insert(db) }
            try FollowedAccount.write(marker, in: db)
        }
    }

    /// Read through the record, not through the package's own cursor.
    func copies() throws -> [Copy] {
        try user.writer.read { try Copy.order(Column("id")).fetchAll($0) }
    }

    func marker() throws -> String? {
        try user.writer.read { try String.fetchOne($0, sql: "SELECT value FROM app_state WHERE key = 'backup_account'") }
    }

    func execute(_ sql: String, _ arguments: StatementArguments = []) throws {
        try user.writer.write { try $0.execute(sql: sql, arguments: arguments) }
    }

    /// Every stored value the import could change, as SQLite holds it.
    func contents() throws -> [String] {
        try user.writer.read { db in
            try ["copies", "app_state", "catalog_print_overlay"].flatMap { table in
                try Row.fetchAll(db, sql: "SELECT * FROM \(table) ORDER BY 1").map { "\(table) \($0.debugDescription)" }
            }
        }
    }

    func safetyBackupNames() -> [String] {
        ((try? FileManager.default.contentsOfDirectory(atPath: safetyBackups.path(percentEncoded: false))) ?? []).sorted()
    }

    // Copies and files

    static func id(_ number: Int) -> UUID { UUID(uuidString: BackupText.id(number))! }

    /// The same copy each time for the same arguments; it changed `minutes` after it was added.
    static func copy(_ number: Int, name: String? = nil, print: UUID? = nil, notes: String? = nil, minutes: Int = 0) -> Copy {
        let added = Date(timeIntervalSince1970: 1_780_308_000)
        return Copy(
            id: id(number), name: name ?? "Card \(number)", setCode: "STA", collectorNumber: "\(number)", catalogPrintID: print,
            finish: .foil, condition: .lightPlayed, notes: notes, insertedAt: added, updatedAt: added.addingTimeInterval(Double(minutes) * 60))
    }

    static func file(_ copies: [Copy], account: UUID?) -> Data {
        BackupWriter.encode(copies, exportedAt: now, source: "web", account: account)
    }

    // Imports

    func preview(_ file: Data, _ mode: BackupMode) async throws -> BackupPreview {
        try await service.previewBackup(file, mode: mode, progress: nil)
    }

    /// Previews and applies at once; the import must be applied.
    @discardableResult
    func apply(_ file: Data, _ mode: BackupMode) async throws -> BackupApplied {
        let outcome = try await service.applyBackup(file, preview: try await preview(file, mode), progress: nil)
        guard case .applied(let applied) = outcome else { throw FixtureError("The import was not applied: \(outcome)") }
        return applied
    }
}

extension BackupApplied {
    /// Created, updated, deleted, unchanged, kept, and skipped.
    var counts: [Int] { [copiesCreated, copiesUpdated, copiesDeleted, copiesUnchanged, copiesKeptNewer, copiesSkipped] }
}

extension BackupTotals {
    /// In the order of `BackupApplied.counts`.
    var counts: [Int] { [copiesToCreate, copiesToUpdate, copiesToDelete, copiesUnchanged, copiesKeptNewer, copiesSkipped] }
}

/// Stands in front of another catalog and says when it is asked, and by which read.
struct SpyPrintCatalog: PrintCatalog {
    enum Call: Equatable { case prints(Set<UUID>), setCodes, basePrints(Set<UUID>), applyingOverlay(isWriting: Bool) }

    let catalog: any PrintCatalog
    let calls = Recorder<Call>()
    /// Runs as `basePrints` answers, before an apply's transaction.
    var afterBasePrints: @Sendable () throws -> Void = {}
    /// Runs as `prints(ids:)` answers, with how often that read has been asked.
    var afterPrints: @Sendable (Int) throws -> Void = { _ in }

    func prints(ids: Set<UUID>) async throws -> [UUID: PrintFacts] {
        calls.append(.prints(ids))
        let prints = try await catalog.prints(ids: ids)
        try afterPrints(calls.values.count { if case .prints = $0 { true } else { false } })
        return prints
    }

    func prints(setCodes: Set<String>) async throws -> [PrintFacts] {
        calls.append(.setCodes)
        return try await catalog.prints(setCodes: setCodes)
    }

    func basePrints(ids: Set<UUID>) async throws -> [UUID: PrintFacts] {
        calls.append(.basePrints(ids))
        let prints = try await catalog.basePrints(ids: ids)
        try afterBasePrints()
        return prints
    }

    func applyingOverlay(to base: [UUID: PrintFacts], in db: Database) throws -> [UUID: PrintFacts] {
        // A connection that only reads refuses even a statement that deletes nothing.
        let canWrite = (try? db.execute(sql: "DELETE FROM copies WHERE 0")) != nil
        calls.append(.applyingOverlay(isWriting: db.isInsideTransaction && canWrite))
        return try catalog.applyingOverlay(to: base, in: db)
    }
}

/// Gives the ids in order, then the last one again and again.
final class IDSequence: Sendable {
    private let ids: Mutex<[UUID]>
    init(_ ids: [UUID]) { self.ids = Mutex(ids) }
    func next() -> UUID { ids.withLock { $0.count > 1 ? $0.removeFirst() : $0[0] } }
}
