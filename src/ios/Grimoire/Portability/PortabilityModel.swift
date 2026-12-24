// What the Import And Export screen works with: reading the files it is given (design, Decision
// 11), and the file issue an `import_previewed` event carries.
import Foundation
import GrimoireEvents
import GrimoirePortability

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
