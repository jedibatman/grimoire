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
}
