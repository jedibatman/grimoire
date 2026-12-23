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

    /// Writes `copies`, which must be in id order, and `account` to a new file, then reads the
    /// file back and holds it to them, member for member. A failure leaves no file.
    func save(
        _ copies: [Copy], account: UUID?, at date: Date, before: @escaping (BackupApplyStep) throws -> Void
    ) throws -> URL {
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        let url = try write(copies, account: account, at: date, before: before)
        do {
            try before(.checkSafetyBackup(url))
            try check(url, holds: copies, account: account)
            return url
        } catch {
            discard(url)
            throw error
        }
    }

    /// Removes the backup of a replace that changed nothing.
    func discard(_ url: URL) {
        try? FileManager.default.removeItem(at: url)
    }

    /// Deletes the backups beyond the newest 5, but never `saved`, the one just written, which a
    /// clock set back can make look old. It deletes only files whose whole name is one this app
    /// gives. A backup it cannot delete stays, to be tried again after the next replace.
    func prune(keeping saved: URL) {
        let files = (try? FileManager.default.contentsOfDirectory(at: directory, includingPropertiesForKeys: [.isRegularFileKey])) ?? []
        let backups = files.compactMap { file in Name(file.lastPathComponent).map { (name: $0, file: file) } }
            .filter { (try? $0.file.resourceValues(forKeys: [.isRegularFileKey]).isRegularFile) == true }
            .sorted { $1.name < $0.name }
        for backup in backups.dropFirst(Self.kept) where backup.name != Name(saved.lastPathComponent) {
            discard(backup.file)
        }
    }

    /// Creates the file under the first name of that second that nothing has.
    private func write(
        _ copies: [Copy], account: UUID?, at date: Date, before: @escaping (BackupApplyStep) throws -> Void
    ) throws -> URL {
        for number in 1...Name.maxNumber {
            let url = directory.appending(path: Name(date: date, number: number).text)
            do {
                try BackupWriter.write(
                    to: url, exportedAt: date, source: CollectionPortability.source, account: account, progress: nil,
                    before: { try before(.saveSafetyBackup($0)) }, copies: { append in for copy in copies { try append(copy) } })
                return url
            } catch Errno.fileExists {
                continue
            }
        }
        throw SafetyBackupError.noFreeName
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
    /// extension for the later ones of a second.
    struct Name: Comparable {
        static let maxNumber = 99
        private static let prefix = "grimoire-safety-"

        let stamp: String, number: Int

        init(date: Date, number: Int) {
            stamp = Timestamp.string(from: date).filter { $0 != "-" && $0 != ":" }
            self.number = number
        }

        /// Nil unless `text` is, byte for byte, a name `init(date:number:)` gives.
        init?(_ text: String) {
            guard let match = text.wholeMatch(of: /grimoire-safety-(\d{4})(\d\d)(\d\d)T(\d\d)(\d\d)(\d\d)Z(?:-(\d\d?))?\.grimoirebackup/) else {
                return nil
            }
            let (_, year, month, day, hour, minute, second, number) = match.output
            guard let date = Timestamp.date(from: "\(year)-\(month)-\(day)T\(hour):\(minute):\(second)Z") else { return nil }
            self.init(date: date, number: number.flatMap { Int($0) } ?? 1)
            guard self.number >= 1, self.text.utf8.elementsEqual(text.utf8) else { return nil }
        }

        var text: String { "\(Self.prefix)\(stamp)\(number == 1 ? "" : "-\(number)").\(BackupFormat.fileExtension)" }

        static func < (a: Name, b: Name) -> Bool { (a.stamp, a.number) < (b.stamp, b.number) }
    }
}
