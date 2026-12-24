// What the Import And Export screen works with (design, Decision 11): the app's one
// CollectionPortability, the backup import on screen, reading the files the app is given, and the
// file issue an `import_previewed` event carries.
import Foundation
import GrimoireData
import GrimoireEvents
import GrimoirePortability
import Observation
import ObjectiveC
import UniformTypeIdentifiers

/// One for the process: `of(_:)` keeps it with the AppModel, not with a view, because a view's
/// state ends with its window, and the one-export-at-a-time rule and the launch's clearing hold
/// only within one CollectionPortability.
@MainActor @Observable
final class PortabilityModel {
    /// A backup on its way in, as the Import Backup sheet shows it. Nothing here is imported.
    struct BackupImport: Identifiable {
        enum Stage {
            case reading
            /// The merge preview of `data`, the file's bytes, which an apply needs again.
            case preview(BackupPreview, data: Data)
            case refused(ImportFileProblem)
            /// The collection or the catalog could not be read; for "Details" only.
            case failed(details: String)
            /// The sentence for a collection or a catalog that could not be opened.
            case unavailable(String)
        }

        /// New for each opened file, so the sheet can drop what it held for the last one.
        let id = UUID()
        var stage = Stage.reading
    }

    /// Nil when the collection could not be opened. With the catalog unavailable it still exports.
    let portability: CollectionPortability?
    /// Why nothing can be imported: the collection or the catalog could not be opened. Nil when
    /// both are ready.
    let importUnavailable: String?
    /// What the Import Backup sheet shows; nil when it is closed.
    private(set) var backupImport: BackupImport?

    @ObservationIgnored private let files: ImportFileReader
    @ObservationIgnored private var launched = false
    @ObservationIgnored private var backupReading: Task<Void, Never>?
    @ObservationIgnored private var isImporting = false
    /// The last backup opened while an import was being saved.
    @ObservationIgnored private var waitingBackup: URL?

    /// `Documents/Safety Backups/`, which Files shows; under the UI test switch, a temporary folder.
    static func safetyBackupDirectory(uiTesting: Bool) -> URL {
        guard uiTesting else { return .documentsDirectory.appending(path: "Safety Backups", directoryHint: .isDirectory) }
        return FileManager.default.temporaryDirectory
            .appending(path: "grimoire-ui-test-safety-backups-\(UUID().uuidString)", directoryHint: .isDirectory)
    }

    init(appModel: AppModel, files: ImportFileReader = ImportFileReader(), safetyBackupDirectory: URL? = nil) {
        self.files = files
        if let user = appModel.userDatabase, let collection = appModel.collection, let catalog = appModel.effectiveCatalog {
            portability = CollectionPortability(
                user: user, catalog: EffectivePrintCatalog(catalog), collection: collection,
                safetyBackupDirectory: safetyBackupDirectory ?? Self.safetyBackupDirectory(uiTesting: appModel.uiTesting),
                exportDirectory: appModel.exportDirectory.appending(path: "Exports", directoryHint: .isDirectory))
            importUnavailable = appModel.catalog == nil ? SettingsView.catalogProblem : nil
        } else {
            portability = nil
            importUnavailable = AppTab.collectionUnavailable
        }
    }

    private static let key = UnsafeRawPointer(UnsafeMutableRawPointer.allocate(byteCount: 1, alignment: 1))

    /// The one model of `appModel`, made at the first call and kept as long as it.
    static func of(_ appModel: AppModel) -> PortabilityModel {
        if let model = objc_getAssociatedObject(appModel, key) as? PortabilityModel { return model }
        let model = PortabilityModel(appModel: appModel)
        objc_setAssociatedObject(appModel, key, model, .OBJC_ASSOCIATION_RETAIN_NONATOMIC)
        return model
    }

    /// Once per process: removes the export that an earlier run left. Later calls, such as a new
    /// window's, do nothing, since an export of this run may be on offer.
    func launch() {
        guard !launched else { return }
        launched = true
        try? portability?.clearExports()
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
    /// being saved waits for its end.
    func openBackup(_ url: URL) {
        guard !isImporting else {
            waitingBackup = url
            return
        }
        backupReading?.cancel()
        guard let portability, importUnavailable == nil else {
            backupImport = BackupImport(stage: .unavailable(importUnavailable ?? AppTab.collectionUnavailable))
            return
        }
        let opened = BackupImport()
        backupImport = opened
        backupReading = Task { [files] in
            let stage = await Self.preview(url, files: files, portability: portability)
            // Another file may have been opened, or the sheet closed, meanwhile.
            guard backupImport?.id == opened.id else { return }
            backupImport?.stage = stage
        }
    }

    private static func preview(
        _ url: URL, files: ImportFileReader, portability: CollectionPortability
    ) async -> BackupImport.Stage {
        do {
            let data = try await files.read(url, as: .backup)
            return .preview(try await portability.previewBackup(data, mode: .merge, progress: nil), data: data)
        } catch let problem as ImportFileProblem {
            return .refused(problem)
        } catch {
            return .failed(details: String(describing: error))
        }
    }

    /// Closes the Import Backup sheet and stops what it was reading.
    func closeBackupImport() {
        backupReading?.cancel()
        backupImport = nil
    }

    /// Runs `work`, which saves an import. A backup opened meanwhile leaves the sheet alone and
    /// is shown when `work` ends; of several, the last.
    func whileImporting<Answer>(_ work: () async throws -> Answer) async rethrows -> Answer {
        isImporting = true
        defer {
            isImporting = false
            if let url = waitingBackup {
                waitingBackup = nil
                openBackup(url)
            }
        }
        return try await work()
    }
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

/// Why a file's bytes could not be had.
enum ImportFileProblem: Error, Equatable {
    /// The file is over its kind's limit: the importers' `file_too_large`.
    case tooLarge
    /// The file is still in iCloud or with another file provider.
    case notDownloaded
    /// The system's own words, which may hold a path: for "Details" only.
    case unreadable(details: String)
}

/// Reads a file that the reader chose or opened. The members are the system's calls, which a
/// test can replace.
struct ImportFileReader: Sendable {
    struct Facts: Equatable, Sendable {
        /// Nil when the system does not say.
        let size: Int?
        let isDownloaded: Bool
    }

    var startAccess: @Sendable (URL) -> Bool = { $0.startAccessingSecurityScopedResource() }
    var stopAccess: @Sendable (URL) -> Void = { $0.stopAccessingSecurityScopedResource() }
    var facts: @Sendable (URL) -> Facts = Self.facts
    /// The file's bytes, up to the given number of them.
    var contents: @Sendable (URL, Int) throws -> Data = Self.contents

    /// The whole file, read off the main actor inside its security scope when the system grants
    /// one. A file over its kind's limit is refused by its size, before anything is read. The
    /// size may be unknown or out of date, so the read also stops one byte past the limit.
    /// Throws an `ImportFileProblem`, or `CancellationError`.
    @concurrent
    func read(_ url: URL, as kind: ImportFileKind) async throws -> Data {
        // False for a file that needs no scope, such as one copied into the app's inbox.
        let hasScope = startAccess(url)
        defer { if hasScope { stopAccess(url) } }

        let facts = facts(url)
        // Reading it would wait for the download, however long that takes.
        guard facts.isDownloaded else { throw ImportFileProblem.notDownloaded }
        if let size = facts.size, size > kind.maxBytes { throw ImportFileProblem.tooLarge }
        let data: Data
        do {
            data = try contents(url, kind.maxBytes + 1)
        } catch let error as CancellationError {
            throw error
        } catch {
            throw ImportFileProblem.unreadable(details: String(describing: error))
        }
        guard data.count <= kind.maxBytes else { throw ImportFileProblem.tooLarge }
        return data
    }

    private static func facts(_ url: URL) -> Facts {
        var info = stat()
        let isKnown = stat(url.path(percentEncoded: false), &info) == 0
        var url = url
        url.removeAllCachedResourceValues()
        let status = try? url.resourceValues(forKeys: [.ubiquitousItemDownloadingStatusKey]).ubiquitousItemDownloadingStatus
        // A file provider's file can have its size here and its contents elsewhere.
        let isDataless = isKnown && info.st_flags & UInt32(SF_DATALESS) != 0
        return Facts(size: isKnown ? Int(info.st_size) : nil, isDownloaded: status != .notDownloaded && !isDataless)
    }

    private static func contents(_ url: URL, _ maxBytes: Int) throws -> Data {
        let file = try FileHandle(forReadingFrom: url)
        defer { try? file.close() }
        var data = Data()
        while data.count < maxBytes {
            try Task.checkCancellation()
            guard let chunk = try file.read(upToCount: min(1 << 20, maxBytes - data.count)), !chunk.isEmpty else { break }
            data.append(chunk)
        }
        return data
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
