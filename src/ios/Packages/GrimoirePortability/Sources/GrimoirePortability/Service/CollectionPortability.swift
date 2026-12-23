// Exports and imports of the whole collection (design, Interfaces). A thrown error means a read
// or write failed and nothing was written.
import Foundation
import GRDB
import GrimoireCollection
import GrimoireData
import Synchronization

public struct PortabilityProgress: Sendable, Equatable {
    public enum Phase: String, Sendable { case reading, saving, exporting }
    public let phase: Phase, done: Int, total: Int
}

public struct BackupExport: Sendable, Equatable {
    public let fileURL: URL, copyCount: Int, exportedAt: Date
}

public struct BackupPreview: Sendable, Equatable {
    public let plan: BackupPlan, previewedAt: Date
    public let collectionDigest: String   // CollectionDigest of the copies the plan was built against
}

public struct BackupApplied: Sendable, Equatable {
    public let copiesCreated, copiesUpdated, copiesDeleted, copiesUnchanged, copiesKeptNewer, copiesSkipped: Int
    public let safetyBackupURL: URL?      // replace only
}

/// How an apply ended; only `applied` wrote anything. `safetyBackupFailed` holds the details.
public enum BackupApplyOutcome: Sendable, Equatable {
    case applied(BackupApplied), stale(BackupPreview), incomplete(BackupPreview), safetyBackupFailed(String)
}

/// An export is running, so the exports folder is in use.
public struct ExportInProgressError: Error, Equatable {}

public final class CollectionPortability: Sendable {
    /// What this app writes as a backup's `source`.
    static let source = "ios"

    let user: UserDatabase
    let catalog: any PrintCatalog
    let collection: CollectionService
    let safetyBackupDirectory: URL
    let exportDirectory: URL
    let now: @Sendable () -> Date
    let newID: @Sendable () -> UUID
    private let isExporting = Mutex(false)

    /// `newID` gives the ids of copies added under a fresh one, version 4 as `UUID()` makes them.
    public init(
        user: UserDatabase, catalog: some PrintCatalog, collection: CollectionService, safetyBackupDirectory: URL,
        exportDirectory: URL, now: @escaping @Sendable () -> Date = { Date() },
        newID: @escaping @Sendable () -> UUID = { UUID() }
    ) {
        self.user = user
        self.catalog = catalog
        self.collection = collection
        self.safetyBackupDirectory = safetyBackupDirectory
        self.exportDirectory = exportDirectory
        self.now = now
        self.newID = newID
    }

    // Export

    /// Writes every copy and the followed account, as one snapshot has them, to a new file in the
    /// exports folder, which it empties first. A failure or a cancellation leaves the folder
    /// empty. Throws `ExportInProgressError`, touching nothing, while another export runs.
    /// Reports 0 copies done at the start, then every 500.
    public func exportBackup(progress: (@Sendable (PortabilityProgress) -> Void)?) async throws -> BackupExport {
        try await exportBackup(progress: progress, hooks: ExportHooks())
    }

    /// Where a test can act during an export.
    struct ExportHooks: Sendable {
        /// Runs once the snapshot is taken, before any copy is read.
        var afterReadStarts: @Sendable () throws -> Void = {}
        var beforeFileStep: @Sendable (BackupFileStep) throws -> Void = { _ in }
    }

    func exportBackup(progress: (@Sendable (PortabilityProgress) -> Void)?, hooks: ExportHooks) async throws -> BackupExport {
        try isExporting.withLock { isExporting in
            guard !isExporting else { throw ExportInProgressError() }
            isExporting = true
        }
        defer { isExporting.withLock { $0 = false } }
        try emptyExportDirectory()
        try FileManager.default.createDirectory(at: exportDirectory, withIntermediateDirectories: true)
        do {
            let export = try await user.writer.read { [exportDirectory, now] db in
                // The first statement takes the snapshot that the rest of this read sees.
                let account = try FollowedAccount.read(db)
                try hooks.afterReadStarts()
                let exportedAt = Timestamp.wholeSeconds(now())
                let total = try StoredCopies.count(db)
                let url = exportDirectory.appending(path: BackupFormat.fileName(exportedAt: exportedAt))
                let report: @Sendable (Int) -> Void = { done in
                    progress?(PortabilityProgress(phase: .exporting, done: done, total: total))
                }
                report(0)
                let count = try BackupWriter.write(
                    to: url, exportedAt: exportedAt, source: Self.source, account: account,
                    progress: report, before: hooks.beforeFileStep,
                    copies: { append in try StoredCopies.forEach(db, append) })
                return BackupExport(fileURL: url, copyCount: count, exportedAt: exportedAt)
            }
            // The database notices a cancellation only while it runs a statement.
            try Task.checkCancellation()
            return export
        } catch {
            // The writer removes a file it fails to write, but not one it completed.
            try? emptyExportDirectory()
            throw error
        }
    }

    /// Empties the exports folder, as at launch. Throws `ExportInProgressError`, touching
    /// nothing, while an export runs.
    public func clearExports() throws {
        // Held to the end, so that an export that starts meanwhile waits for the empty folder.
        try isExporting.withLock { isExporting in
            guard !isExporting else { throw ExportInProgressError() }
            try emptyExportDirectory()
        }
    }

    private func emptyExportDirectory() throws {
        let files: [URL]
        do {
            files = try FileManager.default.contentsOfDirectory(at: exportDirectory, includingPropertiesForKeys: nil)
        } catch CocoaError.fileReadNoSuchFile {
            return
        }
        for file in files { try FileManager.default.removeItem(at: file) }
    }

    // Backup import

    /// Plans what importing the file would do to the collection as it is now, writing nothing.
    /// Reports the file's copies as they are read.
    public func previewBackup(
        _ data: Data, mode: BackupMode, progress: (@Sendable (PortabilityProgress) -> Void)?
    ) async throws -> BackupPreview {
        let document = BackupReader.read(data) { done, total in
            progress?(PortabilityProgress(phase: .reading, done: done, total: total))
        }
        try Task.checkCancellation()
        let prints = try await catalog.prints(ids: document.printIDs)
        let (account, copies) = try await user.writer.read { db in (try FollowedAccount.read(db), try StoredCopies.all(db)) }
        let previewedAt = now()
        return BackupPreview(
            plan: BackupPlanner.plan(
                document, mode: mode, boundAccount: account, prints: prints, current: copies, now: previewedAt),
            previewedAt: previewedAt, collectionDigest: CollectionDigest.digest(copies))
    }

    /// Does what `preview` shows, in one transaction: all of it, or nothing. `data` is the
    /// previewed file. When the collection, the followed account, or a print's finishes changed
    /// since, or the plan is not complete, it writes nothing and answers a preview of what is
    /// there now, made with the given preview's clock reading. A replace first saves the
    /// collection to a safety backup and checks it, or writes nothing. After a thrown error, a
    /// cancellation included, the collection is as it was. Only when the database's commit itself
    /// failed might the import still take effect, at the next launch, and only if the app ends
    /// or the disk fails before this can prevent it; a replace's safety backup then stays in
    /// its folder.
    public func applyBackup(
        _ data: Data, preview: BackupPreview, progress: (@Sendable (PortabilityProgress) -> Void)?
    ) async throws -> BackupApplyOutcome {
        try await applyBackup(data, preview: preview, progress: progress, before: { _ in })
    }

    /// `before` runs ahead of each step, for tests to act or to fail there.
    func applyBackup(
        _ data: Data, preview: BackupPreview, progress: (@Sendable (PortabilityProgress) -> Void)?,
        before: @escaping @Sendable (BackupApplyStep) throws -> Void
    ) async throws -> BackupApplyOutcome {
        let apply = BackupApply(
            file: try await readForApply(data), preview: preview, catalog: catalog,
            safetyBackups: SafetyBackups(directory: safetyBackupDirectory), now: now, newID: newID, progress: progress, before: before)
        do {
            return try await user.writer.writeWithoutTransaction { db in try apply.run(db) }
        } catch let error as FailedCommitError {
            // In a task of its own, since the database does nothing for a canceled one.
            await Task { [user] in try? await user.writer.writeWithoutTransaction(BackupApply.undoFailedCommit) }.value
            throw error.cause
        }
    }

    /// The file's copies, and the bundled catalog's facts of their prints. The catalog never
    /// changes while the app runs; all else is read under the apply's write lock.
    private func readForApply(_ data: Data) async throws -> Handoff<(document: BackupDocument, basePrints: [UUID: PrintFacts])> {
        let document = BackupReader.read(data)
        return Handoff((document, try await catalog.basePrints(ids: document.printIDs)))
    }
}
