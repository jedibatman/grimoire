// What the Import And Export screen works with (design, Decision 11): the app's one
// CollectionPortability, the export on offer, the backup and ManaBox imports on screen, their
// events, reading the files the app is given, and the file issue an `import_previewed` event
// carries. Every import is previewed first, and applies only the preview on screen.
import Foundation
import GrimoireData
import GrimoireEvents
import GrimoirePortability
import Observation
import Synchronization
import UniformTypeIdentifiers

/// One for the process, which GrimoireApp owns: a view's state would end with its window, and
/// the one-export-at-a-time rule and the launch's clearing hold only within one
/// CollectionPortability.
@MainActor @Observable
final class PortabilityModel {
    typealias BackupImport = FileImport<BackupImportPreview>
    typealias ManaBoxImport = FileImport<ManaBoxImportPreview>

    static let toastKey = "portability"

    /// Nil when the collection could not be opened. With the catalog unavailable it still exports.
    let portability: CollectionPortability?
    /// Why nothing can be imported: the collection or the catalog could not be opened. Nil when
    /// both are ready.
    let importUnavailable: String?
    /// Where results show. The import sheets take it from here, since the Import Backup sheet's
    /// window inherits no environment.
    var toasts: ToastCenter { appModel.toasts }

    /// What the Import Backup sheet shows; nil when it is closed.
    private(set) var backupImport: BackupImport?
    /// What the Import ManaBox CSV sheet shows; nil when it is closed.
    private(set) var manaBoxImport: ManaBoxImport?
    /// Whether an import is being saved.
    private(set) var isImporting = false
    /// Whether the reader can choose a file now. Not during an export: iOS drops the file exporter
    /// when a file picker or a sheet is open as the export ends.
    var canImport: Bool { importUnavailable == nil && !isImporting && !isExporting }

    private(set) var isExporting = false
    let exportProgress = ProgressStatus()
    /// The export on offer, whose file stays until the next export starts.
    private(set) var export: BackupExport?
    /// Why the last export failed; for "Details" only.
    private(set) var exportFailure: String?

    @ObservationIgnored private let appModel: AppModel
    @ObservationIgnored private let files: ImportFileReader
    @ObservationIgnored private var launched = false
    /// The last backup opened while an import was being saved. It waits until the sheet is closed.
    @ObservationIgnored private var waitingBackup: URL?
    /// Whether that import was a ManaBox file's, so that it is the ManaBox sheet to wait for.
    @ObservationIgnored private var waitsForManaBox = false

    /// `Documents/Safety Backups/`, which Files shows; under the UI test switch, a temporary folder.
    static func safetyBackupDirectory(uiTesting: Bool) -> URL {
        guard uiTesting else { return .documentsDirectory.appending(path: "Safety Backups", directoryHint: .isDirectory) }
        return FileManager.default.temporaryDirectory
            .appending(path: "grimoire-ui-test-safety-backups-\(UUID().uuidString)", directoryHint: .isDirectory)
    }

    /// `prints` stands in for the app's catalog, for tests.
    init(
        appModel: AppModel, files: ImportFileReader = ImportFileReader(), safetyBackupDirectory: URL? = nil,
        prints: (any PrintCatalog)? = nil
    ) {
        self.appModel = appModel
        self.files = files
        if let user = appModel.userDatabase, let collection = appModel.collection, let catalog = appModel.effectiveCatalog {
            let prints: any PrintCatalog = prints ?? EffectivePrintCatalog(catalog)
            portability = CollectionPortability(
                user: user, catalog: prints, collection: collection,
                safetyBackupDirectory: safetyBackupDirectory ?? Self.safetyBackupDirectory(uiTesting: appModel.uiTesting),
                exportDirectory: appModel.exportDirectory.appending(path: "Exports", directoryHint: .isDirectory))
            importUnavailable = appModel.catalog == nil ? SettingsView.catalogProblem : nil
        } else {
            portability = nil
            importUnavailable = AppTab.collectionUnavailable
        }
    }

    /// Once per process: removes the export that an earlier run left. Later calls, such as a new
    /// window's, do nothing, since an export of this run may be on offer.
    func launch() {
        guard !launched else { return }
        launched = true
        try? portability?.clearExports()
    }

    // Exporting

    /// Writes a backup and offers it. The export on offer before goes away first, since its file
    /// does. Answers whether there is a new one; false at once while another export runs.
    @discardableResult
    func exportBackup() async -> Bool {
        guard let portability, !isExporting else { return false }
        isExporting = true
        export = nil
        exportFailure = nil
        let report = exportProgress.start()
        defer {
            isExporting = false
            exportProgress.end()
        }
        do {
            let written = try await portability.exportBackup(progress: report)
            export = written
            appModel.record(ExportDone(kind: .backup, itemCount: written.copyCount))
            return true
        } catch is CancellationError {
            return false
        } catch {
            exportFailure = String(describing: error)
            return false
        }
    }

    /// The system's file exporter, which covers any toast, has closed: with its answer, or nil when
    /// the reader saved nothing. That is no failure, since Share Backup still offers the file.
    func exporterClosed(_ answer: Result<URL, any Error>?) {
        if case .failure(let error) = answer, !(error is CancellationError), (error as? CocoaError)?.code != .userCancelled {
            exportFailure = String(describing: error)
            return
        }
        guard let export else { return }
        toasts.show(PortabilityStrings.exported(export.copyCount), key: Self.toastKey)
    }

    // Importing a backup

    /// A file that another app opened with Grimoire. The app claims only backups; anything else
    /// is ignored.
    func openFile(_ url: URL) {
        guard url.isFileURL, UTType(filenameExtension: url.pathExtension)?.conforms(to: .json) == true else { return }
        openBackup(url)
    }

    /// Reads the file, whatever its name, and shows its merge preview. It imports nothing and
    /// leaves the file as it is. A file opened while another is being read or previewed takes its
    /// place, so what is on screen is always the last file opened; one opened while an import is
    /// being saved waits until the sheet that shows the import's result is closed.
    func openBackup(_ url: URL) {
        guard !isImporting else {
            waitingBackup = url
            waitsForManaBox = backupImport == nil
            return
        }
        start(newBackupImport(url))
    }

    /// What the system's file picker answered. It fails when it cannot give the app the file.
    func chooseBackup(_ result: Result<URL, any Error>) {
        switch result {
        case .success(let url): openBackup(url)
        case .failure(let error):
            guard !isImporting else { return }
            newBackupImport(nil).refuse(.unreadable(details: String(describing: error)))
        }
    }

    private func newBackupImport(_ url: URL?) -> BackupImport {
        waitingBackup = nil
        backupImport?.stop()
        let portability = portability
        let opened = BackupImport(url, mode: .merge, files: files, record: record) { data, mode, progress in
            guard let portability else { throw CancellationError() }   // refused below, so never planned
            return await .make(try await portability.previewBackup(data, mode: mode == .replace ? .replace : .merge, progress: progress))
        }
        backupImport = opened
        return opened
    }

    private func start(_ opened: FileImport<some ImportPreview>) {
        if let importUnavailable { opened.refuse(importUnavailable) } else { opened.prepare() }
    }

    private var record: @MainActor (any UsageEvent) -> Void { { [appModel] event in appModel.record(event) } }

    /// Try Again after a file or a preview that failed. It reads the file on screen once more,
    /// inside a new security scope, unless its bytes are held.
    func retryBackupImport() {
        guard !isImporting else { return }
        backupImport?.prepare()
    }

    /// Plans the same bytes in the other mode. What is on screen until then cannot be imported.
    func setBackupMode(_ mode: BackupMode) {
        let mode: ImportMode = mode == .replace ? .replace : .merge
        guard !isImporting, let backupImport, backupImport.data != nil, backupImport.mode != mode else { return }
        backupImport.prepare(in: mode)
    }

    /// The filled action, or Try Again after an import that failed: imports the preview on screen,
    /// or asks first. `version` is the preview's that the action was shown with; for any other,
    /// this does nothing.
    func importBackup(_ version: UUID) async {
        guard let (shown, preview) = importable(version) else { return }
        shown.failure = nil
        shown.confirmation = preview.confirmation(version: version)
        guard shown.confirmation == nil else { return }
        await apply(preview, of: shown)
    }

    /// The reader said yes to `confirmation`. Does nothing when its preview is gone.
    func confirmBackupImport(_ confirmation: ImportConfirmation) async {
        guard let (shown, preview) = importable(confirmation.version) else { return }
        shown.confirmation = nil
        await apply(preview, of: shown)
    }

    private func importable(_ version: UUID) -> (BackupImport, BackupImportPreview)? {
        guard !isImporting, let backupImport, backupImport.version == version, let preview = backupImport.preview, preview.canImport
        else { return nil }
        return (backupImport, preview)
    }

    private func apply(_ preview: BackupImportPreview, of shown: BackupImport) async {
        guard let portability, let data = shown.data else { return }
        let mode = shown.mode
        await whileImporting {
            let started = ContinuousClock.now
            // The service reports nothing until the plan is rebuilt and the safety backup written.
            let report = shown.progress.start(PortabilityStrings.savingFirst(of: preview.writes))
            defer { shown.progress.end() }
            do {
                let outcome = try await portability.applyBackup(data, preview: preview.preview, progress: report)
                let elapsed = Self.milliseconds(since: started)
                switch outcome {
                case .applied(let applied):
                    appModel.record(ImportDone(
                        kind: .backup, mode: mode, createdCount: applied.copiesCreated, updatedCount: applied.copiesUpdated,
                        deletedCount: applied.copiesDeleted, skippedCount: applied.copiesSkipped,
                        safetyBackup: applied.safetyBackupURL != nil, elapsedMs: elapsed))
                    toasts.show(
                        mode == .replace
                            ? PortabilityStrings.replaced(
                                created: applied.copiesCreated, updated: applied.copiesUpdated, deleted: applied.copiesDeleted)
                            : PortabilityStrings.merged(created: applied.copiesCreated, updated: applied.copiesUpdated),
                        key: Self.toastKey)
                    closeBackupImport()
                case .stale(let current):
                    appModel.record(ImportStale(kind: .backup, mode: mode))
                    shown.show(await .make(current), isStale: true)
                case .incomplete(let current):
                    shown.show(await .make(current))
                case .safetyBackupFailed(let details):
                    appModel.record(ImportFailed(kind: .backup, mode: mode, stage: .safetyBackup))
                    shown.failure = .safetyBackup(details: details)
                }
            } catch is CancellationError {
                // Nothing was written, and nothing failed: the preview stays.
            } catch {
                appModel.record(ImportFailed(kind: .backup, mode: mode, stage: .write))
                shown.failure = .write(details: String(describing: error))
            }
        }
    }

    private static func milliseconds(since start: ContinuousClock.Instant) -> Int {
        Int(start.duration(to: .now) / .milliseconds(1))
    }

    /// The reader closes the Import Backup sheet. An import that is being saved goes on, and its
    /// sheet stays.
    func cancelBackupImport() {
        guard !isImporting else { return }
        backupImport?.cancel()
        backupImport = nil
    }

    /// Closes the Import Backup sheet and stops what it was reading or downloading.
    func closeBackupImport() {
        backupImport?.stop()
        backupImport = nil
    }

    /// The Import Backup sheet has left the screen.
    func backupImportClosed() { showWaitingBackup() }

    private func showWaitingBackup() {
        guard backupImport == nil, manaBoxImport == nil || !waitsForManaBox, let url = waitingBackup else { return }
        openBackup(url)                                      // waits on while an import is being saved
    }

    /// Runs `work`, which saves an import. A backup opened meanwhile leaves the sheet alone: it
    /// is shown when `work` ends if `work` closed the sheet, as after a success, and otherwise
    /// once the reader has closed the failure or the new preview. Of several, the last is shown.
    func whileImporting<Answer>(_ work: () async throws -> Answer) async rethrows -> Answer {
        isImporting = true
        defer {
            isImporting = false
            showWaitingBackup()
        }
        return try await work()
    }

    // Importing a ManaBox file

    /// Reads the file, whatever its name, and shows what importing it would add.
    func openManaBox(_ url: URL) {
        guard !isImporting else { return }
        start(newManaBoxImport(url))
    }

    /// What the system's file picker answered. It fails when it cannot give the app the file.
    func chooseManaBox(_ result: Result<URL, any Error>) {
        switch result {
        case .success(let url): openManaBox(url)
        case .failure(let error):
            guard !isImporting else { return }
            newManaBoxImport(nil).refuse(.unreadable(details: String(describing: error)))
        }
    }

    private func newManaBoxImport(_ url: URL?) -> ManaBoxImport {
        manaBoxImport?.stop()
        let portability = portability
        let opened = ManaBoxImport(url, mode: .add, files: files, record: record) { data, _, _ in
            guard let portability else { throw CancellationError() }   // refused below, so never planned
            return await .make(try await portability.previewManaBox(data))
        }
        manaBoxImport = opened
        return opened
    }

    /// Try Again after a file or a preview that failed.
    func retryManaBoxImport() {
        guard !isImporting else { return }
        manaBoxImport?.prepare()
    }

    /// The filled action, or Try Again after an import that failed: adds the copies of the preview
    /// on screen. `version` is the preview's that the action was shown with; for any other, this
    /// does nothing.
    func importManaBox(_ version: UUID) async {
        guard !isImporting, let shown = manaBoxImport, shown.version == version, let preview = shown.preview, preview.canImport,
              let portability, let data = shown.data
        else { return }
        shown.failure = nil
        await whileImporting {
            let started = ContinuousClock.now
            _ = shown.progress.start(PortabilityStrings.savingAll(preview.preview.totals.copiesToAdd))
            defer { shown.progress.end() }
            do {
                let outcome = try await portability.applyManaBox(data, preview: preview.preview)
                let elapsed = Self.milliseconds(since: started)
                switch outcome {
                case .applied(let applied):
                    appModel.record(ImportDone(
                        kind: .manaBoxCSV, mode: .add, createdCount: applied.copiesAdded, updatedCount: 0, deletedCount: 0,
                        skippedCount: applied.rowsSkipped, safetyBackup: false, elapsedMs: elapsed))
                    if let row = preview.firstImportable, let finish = row.finish, let condition = row.condition {
                        appModel.record(CopyAdded(
                            source: .imported, count: applied.copiesAdded, finish: .init(rawValue: finish.rawValue) ?? .nonfoil,
                            condition: .init(rawValue: condition.rawValue) ?? .nearMint, finishFellBack: false))
                    }
                    toasts.show(PortabilityStrings.imported(applied.copiesAdded), key: Self.toastKey)
                    closeManaBoxImport()
                case .stale(let current):
                    appModel.record(ImportStale(kind: .manaBoxCSV, mode: .add))
                    shown.show(await .make(current), isStale: true)
                case .incomplete(let current):
                    shown.show(await .make(current))
                }
            } catch is CancellationError {
                // Nothing was written, and nothing failed: the preview stays.
            } catch {
                appModel.record(ImportFailed(kind: .manaBoxCSV, mode: .add, stage: .write))
                shown.failure = .write(details: String(describing: error))
            }
        }
    }

    /// The reader closes the Import ManaBox CSV sheet, unless its import is being saved.
    func cancelManaBoxImport() {
        guard !isImporting else { return }
        manaBoxImport?.cancel()
        manaBoxImport = nil
    }

    private func closeManaBoxImport() {
        manaBoxImport?.stop()
        manaBoxImport = nil
    }

    /// The Import ManaBox CSV sheet has left the screen.
    func manaBoxImportClosed() { showWaitingBackup() }
}

/// The export that one screen offers in the system's file exporter.
@MainActor @Observable
final class ExportOffer {
    private(set) var shown: BackupExport?
    /// Whether the usage log is being written or shared. Its share sheet and the file exporter
    /// would keep each other away, so only one export runs at a time.
    var isExportingLog = false

    /// Exports, and offers the file once no import window covers the app. An exporter that iOS
    /// dropped leaves its offer behind, so each export starts without one.
    func export(from model: PortabilityModel) async {
        guard !isExportingLog else { return }
        shown = nil
        guard await model.exportBackup() else { return }
        for await isUncovered in Observations({ model.backupImport == nil }) where isUncovered { break }
        shown = model.export
    }

    /// The file exporter has closed. What became of the file, iOS says right after.
    func closed() { shown = nil }
}

// Reading files

enum ImportFileKind: Sendable {
    case backup, manaBoxCSV

    var maxBytes: Int {
        switch self {
        case .backup: BackupFormat.maxFileBytes
        case .manaBoxCSV: ManaBoxLimits.maxFileBytes
        }
    }
}

/// Why a file's bytes could not be had. The details are the system's own words, which may hold a
/// path: for "Details" only.
enum ImportFileProblem: Error, Equatable {
    /// The file is over its kind's limit: the importers' `file_too_large`.
    case tooLarge
    /// The file is elsewhere, such as in iCloud, and did not come, as when the phone is offline.
    case downloadFailed(details: String)
    case unreadable(details: String)
}

/// Reads a file that the reader chose or opened. The members are the system's calls, which a
/// test can replace.
struct ImportFileReader: Sendable {
    struct Facts: Equatable, Sendable {
        /// Nil when the system does not say. Known for most files that are not downloaded.
        let size: Int?
        let isDownloaded: Bool

        init(size: Int?, isDownloaded: Bool) {
            self.size = size
            self.isDownloaded = isDownloaded
        }

        /// From the file's `stat` flags and iCloud's status. A file provider's file can have its
        /// size here and its contents elsewhere, which only the flags say.
        init(size: Int?, flags: UInt32, status: URLUbiquitousItemDownloadingStatus?) {
            self.init(size: size, isDownloaded: status != .notDownloaded && flags & UInt32(SF_DATALESS) == 0)
        }
    }

    /// Reads the file at the URL it has now, looking now and then whether it was canceled.
    typealias CoordinatedBody = @Sendable (URL, () -> Bool) throws -> Data

    var startAccess: @Sendable (URL) -> Bool = { $0.startAccessingSecurityScopedResource() }
    var stopAccess: @Sendable (URL) -> Void = { $0.stopAccessingSecurityScopedResource() }
    var facts: @Sendable (URL) -> Facts = Self.facts
    /// Runs the body once the file is here and no one writes it.
    var coordinate: @Sendable (URL, @escaping CoordinatedBody) async throws -> Data = CoordinatedRead.run
    /// The file's bytes, up to the given number of them.
    var contents: @Sendable (URL, Int, () -> Bool) throws -> Data = Self.contents

    /// The whole file, read off the main actor inside its security scope when the system grants
    /// one. A file over its kind's limit is refused by its size, before anything is downloaded or
    /// read. The size may be unknown or out of date, so the read also stops one byte past the
    /// limit. `onDownload` hears true when the file must be downloaded first and false once it
    /// has been read. Throws an `ImportFileProblem`, or `CancellationError` soon after a
    /// cancellation, also in the middle of a download.
    @concurrent
    func read(
        _ url: URL, as kind: ImportFileKind, onDownload: @escaping @MainActor @Sendable (Bool) -> Void = { _ in }
    ) async throws -> Data {
        // False for a file that needs no scope, such as one copied into the app's inbox.
        let hasScope = startAccess(url)
        defer { if hasScope { stopAccess(url) } }

        let facts = facts(url)
        if let size = facts.size, size > kind.maxBytes { throw ImportFileProblem.tooLarge }
        if !facts.isDownloaded { await onDownload(true) }
        let data: Data
        do {
            data = try await coordinate(url) { [contents] url, isCanceled in try contents(url, kind.maxBytes + 1, isCanceled) }
        } catch {
            try Task.checkCancellation()
            let details = String(describing: error)
            throw self.facts(url).isDownloaded
                ? ImportFileProblem.unreadable(details: details) : ImportFileProblem.downloadFailed(details: details)
        }
        try Task.checkCancellation()
        if !facts.isDownloaded { await onDownload(false) }
        guard data.count <= kind.maxBytes else { throw ImportFileProblem.tooLarge }
        return data
    }

    private static func facts(_ url: URL) -> Facts {
        var info = stat()
        let isKnown = stat(url.path(percentEncoded: false), &info) == 0
        var url = url
        url.removeAllCachedResourceValues()
        let status = try? url.resourceValues(forKeys: [.ubiquitousItemDownloadingStatusKey]).ubiquitousItemDownloadingStatus
        // A failed `stat` leaves the flags 0.
        return Facts(size: isKnown ? Int(info.st_size) : nil, flags: info.st_flags, status: status)
    }

    private static func contents(_ url: URL, _ maxBytes: Int, _ isCanceled: () -> Bool) throws -> Data {
        let file = try FileHandle(forReadingFrom: url)
        defer { try? file.close() }
        var data = Data()
        while data.count < maxBytes {
            guard !isCanceled() else { throw CancellationError() }
            guard let chunk = try file.read(upToCount: min(1 << 20, maxBytes - data.count)), !chunk.isEmpty else { break }
            data.append(chunk)
        }
        return data
    }
}

/// One coordinated read, which downloads the file if need be. The system calls back when the file
/// is ready, so the wait holds no thread; the read then runs on a queue of its own.
private final class CoordinatedRead: Sendable {
    // Safe to share: `cancel()` may be called from any thread, and nothing else is after the start.
    private nonisolated(unsafe) let coordinator = NSFileCoordinator()
    private let isCanceled = Mutex(false)

    static func run(_ url: URL, _ body: @escaping ImportFileReader.CoordinatedBody) async throws -> Data {
        let read = CoordinatedRead()
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { read.start(url, body, $0) }
        } onCancel: {
            read.cancel()
        }
    }

    private func start(
        _ url: URL, _ body: @escaping ImportFileReader.CoordinatedBody, _ continuation: CheckedContinuation<Data, any Error>
    ) {
        let queue = OperationQueue()
        queue.qualityOfService = .userInitiated
        let intent = NSFileAccessIntent.readingIntent(with: url)
        coordinator.coordinate(with: [intent], queue: queue) { [self] error in
            continuation.resume(with: Result {
                if let error { throw error }
                return try body(intent.url) { self.isCanceled.withLock { $0 } }
            })
        }
    }

    private func cancel() {
        isCanceled.withLock { $0 = true }
        coordinator.cancel()
    }
}

// Events

// No `default`: a new file-level code must get its own token to compile.
extension ImportPreviewed.FileIssue {
    /// The token for a backup's file issue; `noIssue` only for nil.
    init(_ issue: BackupFileIssue?) {
        self = switch issue {
        case nil: .noIssue
        case .fileTooLarge: .fileTooLarge
        case .invalidEncoding: .invalidEncoding
        case .malformedJSON: .malformedJSON
        case .unsupportedFormat: .unsupportedFormat
        case .newerVersion: .newerVersion
        case .unsupportedVersion: .unsupportedVersion
        case .invalidDocument: .invalidDocument
        case .tooManyCopies: .tooManyCopies
        case .duplicateCopyID: .duplicateCopyID
        case .noImportableCopies: .noImportableCopies
        case .rowErrorsBlockReplace: .rowErrorsBlockReplace
        }
    }

    /// The token for a ManaBox file's file issue; `noIssue` only for nil.
    init(_ issue: ManaBoxFileIssue?) {
        self = switch issue {
        case nil: .noIssue
        case .fileTooLarge: .fileTooLarge
        case .invalidEncoding: .invalidEncoding
        case .malformedCSV: .malformedCSV
        case .unsupportedCSVHeader: .unsupportedCSVHeader
        case .tooManyRows: .tooManyRows
        case .emptyImport: .emptyImport
        case .importTooLarge: .importTooLarge
        case .noImportableRows: .noImportableRows
        }
    }
}
