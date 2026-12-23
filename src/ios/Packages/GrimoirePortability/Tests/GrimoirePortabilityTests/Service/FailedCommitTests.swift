// A commit that fails can still take effect: when the disk fills after SQLite wrote the whole
// transaction to the -wal file, the app goes on with the old collection, but the next one to open
// the database after a kill finds the new one (design, Decision 8).
#if os(macOS)
import Foundation
import GRDB
import GrimoireData
import Testing
@testable import GrimoirePortability

@Suite(.timeLimit(.minutes(5))) struct FailedCommitTests {
    private static let before = (1...3).map { TestPhone.copy($0, notes: "before") }
    /// More pages than one region of the -shm index covers.
    private static let imported = (3...14_000).map { number in
        TestPhone.copy(number, name: String(repeating: "n", count: 240), notes: String(repeating: "\u{6F22}", count: 255), minutes: 1)
    }

    /// Applies the import over `before`, its commit failing, and then dies as if killed.
    private static func applyAndDie(_ mode: BackupMode, in folder: URL, whileReading: Bool = false) async throws {
        FillingDisk.install()
        let phone = try TestPhone(folder)
        try phone.store(before, following: TestPhone.marker)
        // The whole transaction reaches the -wal file at its commit, and not before.
        try await phone.user.writer.writeWithoutTransaction { try $0.execute(sql: "PRAGMA cache_size = -1000000") }
        let contents = try phone.contents()
        let file = TestPhone.file(imported, account: mode == .replace ? TestPhone.otherMarker : TestPhone.marker)
        let preview = try await phone.preview(file, mode)
        // A read that began before the import, as a screen's can, holds the -wal file.
        let snapshot = whileReading ? try (phone.user.writer as? DatabasePool)?.makeSnapshot() : nil
        do {
            let outcome = try await phone.service.applyBackup(file, preview: preview, progress: nil) { if $0 == .commit { FillingDisk.fill() } }
            print("Unexpected outcome: \(outcome)")
            exit(2)
        } catch let error as DatabaseError where error.extendedResultCode == .SQLITE_IOERR_SHMSIZE {
            guard try phone.contents() == contents else { exit(3) }
        }
        withExtendedLifetime(snapshot) { dieAsIfKilled() }
    }

    private static func restored(_ folder: URL) throws -> (phone: TestPhone, copies: [Copy]) {
        let phone = try TestPhone(folder)
        return (phone, try phone.copies())
    }

    @Test func aReplaceWhoseCommitFailedDoesNotComeBack() async throws {
        try await TemporaryFolder.use { folder in
            await #expect(processExitsWith: .signal(SIGKILL)) { [folder = folder as URL] in
                try await Self.applyAndDie(.replace, in: folder)
            }
            let (phone, copies) = try Self.restored(folder)
            #expect(copies == Self.before)
            #expect(try phone.marker() == CopyID.text(TestPhone.marker))
            #expect(phone.safetyBackupNames().count == 1)
        }
    }

    @Test func aMergeWhoseCommitFailedDoesNotComeBack() async throws {
        try await TemporaryFolder.use { folder in
            await #expect(processExitsWith: .signal(SIGKILL)) { [folder = folder as URL] in
                try await Self.applyAndDie(.merge, in: folder)
            }
            let copies = try Self.restored(folder).copies
            #expect(copies == Self.before)
        }
    }

    /// Then the commit does come back, and the safety backup is what undoes it.
    @Test func aReplaceThatComesBackLeftItsSafetyBackup() async throws {
        try await TemporaryFolder.use { folder in
            await #expect(processExitsWith: .signal(SIGKILL)) { [folder = folder as URL] in
                try await Self.applyAndDie(.replace, in: folder, whileReading: true)
            }
            let (phone, copies) = try Self.restored(folder)
            #expect(copies.count == Self.imported.count)
            let name = try #require(phone.safetyBackupNames().first)
            try await phone.apply(try Data(contentsOf: phone.safetyBackups.appending(path: name)), .replace)
            #expect(try phone.copies() == Self.before)
            #expect(try phone.marker() == CopyID.text(TestPhone.marker))
        }
    }
}
#endif
