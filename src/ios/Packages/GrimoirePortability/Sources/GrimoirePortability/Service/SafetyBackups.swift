// The backups a replace saves before it changes anything (design, Decision 8), in a folder the
// owner sees in Files.
import Foundation
import GrimoireData
import System

/// Why a saved backup does not count; none names a card.
enum SafetyBackupError: Error, Equatable {
    case noFreeName
    case unreadable(BackupFileIssue)
    case otherAccount
    case otherCopyCount(expected: Int, found: Int)
    case otherCopy(index: Int)
}

struct SafetyBackups: Sendable {
    static let kept = 5

    let directory: URL
    /// Puts a file, or a folder's list of names, on the disk; for tests to watch or to fail.
    var synchronize: @Sendable (FileDescriptor) throws -> Void = { try $0.synchronizeToDisk() }

    /// Writes `copies`, which must be in id order, and `account` to a new file, reads the file
    /// back, and holds it to them, member for member. Until then its name is an unfinished
    /// one, so a file that a kill cuts short never counts as a backup. On return the file and its
    /// name are on the disk. A failure leaves no file.
    func save(
        _ copies: [Copy], account: UUID?, at date: Date, before: @escaping (BackupApplyStep) throws -> Void = { _ in }
    ) throws -> URL {
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        var file = try withFreeName(.unfinished, at: date) { url in
            try BackupWriter.write(
                to: url, exportedAt: date, source: CollectionPortability.source, account: account, progress: nil,
                synchronize: synchronize, before: { try before(.saveSafetyBackup($0)) },
                copies: { append in for copy in copies { try append(copy) } })
        }
        do {
            try before(.checkSafetyBackup(file))
            try check(file, holds: copies, account: account)
            try before(.nameSafetyBackup)
            file = try withFreeName(.finished, at: date) { url in try Self.rename(file, to: url) }
            try before(.synchronizeSafetyBackup)
            // The folder may be new itself, and then its own name is in the folder above.
            for folder in [directory, directory.deletingLastPathComponent()] {
                let descriptor = try FileDescriptor.open(FilePath(folder.path(percentEncoded: false)), .readOnly)
                try descriptor.closeAfter { try synchronize(descriptor) }
            }
            return file
        } catch {
            discard(file)
            throw error
        }
    }

    /// Removes the backup of a replace that changed nothing.
    func discard(_ url: URL) {
        try? FileManager.default.removeItem(at: url)
    }

    /// Deletes the backups beyond the newest 5, but never `saved`, the one just written, which a
    /// clock set back can make look old; and the unfinished files that kills left behind. It
    /// deletes only files whose whole name is one this app gives. One it cannot delete stays, to
    /// be tried again after the next replace.
    func prune(keeping saved: URL) {
        let files = (try? FileManager.default.contentsOfDirectory(at: directory, includingPropertiesForKeys: [.isRegularFileKey])) ?? []
        let named = files.compactMap { file in Name(file.lastPathComponent).map { (name: $0, file: file) } }
            .filter { (try? $0.file.resourceValues(forKeys: [.isRegularFileKey]).isRegularFile) == true }
        let backups = named.filter { $0.name.kind == .finished }.sorted { $1.name < $0.name }
        for backup in backups.dropFirst(Self.kept) where backup.name != Name(saved.lastPathComponent) {
            discard(backup.file)
        }
        for unfinished in named where unfinished.name.kind == .unfinished { discard(unfinished.file) }
    }

    /// Gives `create` the names of that second in turn, until one is free, and returns that file.
    private func withFreeName(_ kind: Name.Kind, at date: Date, create: (URL) throws -> Void) throws -> URL {
        for number in 1...Name.maxNumber {
            let url = directory.appending(path: Name(date: date, number: number, kind: kind).text)
            do {
                try create(url)
                return url
            } catch Errno.fileExists {
                continue
            }
        }
        throw SafetyBackupError.noFreeName
    }

    /// Renames in one step that never replaces what already has the new name.
    private static func rename(_ file: URL, to url: URL) throws {
        guard renamex_np(file.path(percentEncoded: false), url.path(percentEncoded: false), UInt32(RENAME_EXCL)) == 0 else {
            throw Errno(rawValue: errno)
        }
    }

    private func check(_ url: URL, holds copies: [Copy], account: UUID?) throws {
        let document = BackupReader.read(try Data(contentsOf: url))
        if let issue = document.fileIssue { throw SafetyBackupError.unreadable(issue) }
        guard document.header?.account == account else { throw SafetyBackupError.otherAccount }
        guard document.rows.count == copies.count else {
            throw SafetyBackupError.otherCopyCount(expected: copies.count, found: document.rows.count)
        }
        // A row with an error has no copy, so it is not the same as any.
        for (row, copy) in zip(document.rows, copies) where !Copy.isSame(row.copy, copy) {
            throw SafetyBackupError.otherCopy(index: row.index)
        }
    }

    /// `grimoire-safety-<UTC yyyyMMddTHHmmssZ>.grimoirebackup`, with `-2` to `-99` before the
    /// extension for the later ones of a second. Until it is checked, a file ends in `.unfinished`.
    struct Name: Comparable {
        static let maxNumber = 99
        private static let prefix = "grimoire-safety-"

        enum Kind: Substring { case finished = "grimoirebackup", unfinished }

        let stamp: String, number: Int, kind: Kind

        init(date: Date, number: Int, kind: Kind) {
            stamp = Timestamp.string(from: date).filter { $0 != "-" && $0 != ":" }
            self.number = number
            self.kind = kind
        }

        /// Nil unless `text` is, byte for byte, a name `init(date:number:kind:)` gives.
        init?(_ text: String) {
            guard let match = text.wholeMatch(of: /grimoire-safety-(\d{4})(\d\d)(\d\d)T(\d\d)(\d\d)(\d\d)Z(?:-(\d\d?))?\.([a-z]+)/) else {
                return nil
            }
            let (_, year, month, day, hour, minute, second, number, ending) = match.output
            guard let date = Timestamp.date(from: "\(year)-\(month)-\(day)T\(hour):\(minute):\(second)Z"), let kind = Kind(rawValue: ending)
            else { return nil }
            self.init(date: date, number: number.flatMap { Int($0) } ?? 1, kind: kind)
            guard self.number >= 1, self.text.utf8.elementsEqual(text.utf8) else { return nil }
        }

        var text: String { "\(Self.prefix)\(stamp)\(number == 1 ? "" : "-\(number)").\(kind.rawValue)" }

        static func < (a: Name, b: Name) -> Bool { (a.stamp, a.number) < (b.stamp, b.number) }
    }
}

extension FileDescriptor {
    /// Puts the file on the disk itself. A plain `fsync` can leave it in the drive's own cache,
    /// so that is only for a file system that offers nothing better.
    func synchronizeToDisk(full: (CInt) -> CInt = { fcntl($0, F_FULLFSYNC) }, plain: (CInt) -> CInt = { fsync($0) }) throws {
        if full(rawValue) != -1 { return }
        guard [ENOTSUP, EOPNOTSUPP, ENOTTY, EINVAL].contains(errno) else { throw Errno(rawValue: errno) }
        guard plain(rawValue) == 0 else { throw Errno(rawValue: errno) }
    }
}
