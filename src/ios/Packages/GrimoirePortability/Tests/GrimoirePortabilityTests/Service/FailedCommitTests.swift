// A commit that fails can still take effect: when the disk fills after SQLite wrote the whole
// transaction to the -wal file, the app goes on with the old collection, but the next one to open
// the database after a kill finds the new one, unless the apply prevents it (design, Decision 8).
#if os(macOS)
import Foundation
import GRDB
import GrimoireData
import Synchronization
import Testing
@testable import GrimoirePortability

@Suite(.timeLimit(.minutes(5))) struct FailedCommitTests {
    private static let before = (1...3).map { TestPhone.copy($0, notes: "before") }
    /// More pages than one region of the -shm index covers.
    private static let imported = (3...14_000).map { number in
        TestPhone.copy(number, name: String(repeating: "n", count: 240), notes: String(repeating: "\u{6F22}", count: 255), minutes: 1)
    }
    /// The frames that the first region of the -shm index covers, and the bytes of each in the -wal file.
    private static let framesInFirstRegion = 4_062, frameBytes = 4_096 + 24, headerBytes = 32

    /// What else is going on when the commit fails.
    enum Circumstance: String, CaseIterable, Codable {
        case nothing
        /// A read that began before the import, as a screen's can, holds the -wal file.
        case reading
        /// The import's first frame is the one that needs a second region of the -shm index.
        case atTheEndOfARegion
        /// The import's task is canceled while the commit fails.
        case canceling
    }

    /// Applies the import over `before`, its commit failing, and then dies as if killed.
    private static func applyAndDie(_ mode: BackupMode, _ circumstance: Circumstance, in folder: URL) async throws {
        FillingDisk.install()
        let (phone, file, preview) = try await phone(mode, in: folder)
        if circumstance == .atTheEndOfARegion { try fillFirstRegion(phone, folder) }
        let contents = try phone.contents()
        let snapshot = circumstance == .reading ? try (phone.user.writer as? DatabasePool)?.makeSnapshot() : nil

        let started = Mutex(false)
        let apply = Task {
            while !started.withLock({ $0 }) { await Task.yield() }
            return try await phone.service.applyBackup(file, preview: preview, progress: nil) { step in
                if step == .commit { FillingDisk.fill { if circumstance == .canceling { withUnsafeCurrentTask { $0?.cancel() } } } }
            }
        }
        started.withLock { $0 = true }
        do {
            let outcome = try await apply.value
            print("Unexpected outcome: \(outcome)")
            exit(2)
        } catch {
            guard circumstance == .canceling || (error as? DatabaseError)?.extendedResultCode == .SQLITE_IOERR_SHMSIZE,
                apply.isCancelled == (circumstance == .canceling)
            else {
                print("Unexpected error: \(error)")
                exit(3)
            }
        }
        // The disk refused the checkpoint too, which has to make the database file longer. The
        // interruption that a cancellation leaves behind stops it before it writes.
        guard (FillingDisk.refusedWrites > 0) == (circumstance != .canceling) else { exit(4) }
        guard try phone.contents() == contents else { exit(5) }
        withExtendedLifetime(snapshot) { dieAsIfKilled() }
    }

    private static func phone(_ mode: BackupMode, in folder: URL) async throws -> (phone: TestPhone, file: Data, preview: BackupPreview) {
        let phone = try TestPhone(folder)
        try phone.store(before, following: TestPhone.marker)
        // The whole transaction reaches the -wal file at its commit, and not before.
        try await phone.user.writer.writeWithoutTransaction { try $0.execute(sql: "PRAGMA cache_size = -1000000; PRAGMA wal_autocheckpoint = 0; PRAGMA user_version = 7") }
        let file = TestPhone.file(imported, account: mode == .replace ? TestPhone.otherMarker : TestPhone.marker)
        return (phone, file, try await phone.preview(file, mode))
    }

    /// Commits one page at a time until the next frame of the -wal file starts a second region.
    private static func fillFirstRegion(_ phone: TestPhone, _ folder: URL) throws {
        let wal = folder.appending(path: "user.sqlite-wal").path(percentEncoded: false)
        func frames() throws -> Int {
            ((try FileManager.default.attributesOfItem(atPath: wal)[.size] as? Int ?? 0) - headerBytes) / frameBytes
        }
        try phone.user.writer.writeWithoutTransaction { db in
            try db.checkpoint(.truncate)
            // Pages the database file does not have yet, so that a checkpoint must make it longer.
            try db.execute(sql: "CREATE TABLE filler (value); INSERT INTO filler VALUES (zeroblob(100000))")
            while try frames() < framesInFirstRegion { try db.execute(sql: "PRAGMA user_version = 7") }
        }
        guard try frames() == framesInFirstRegion else { exit(6) }
    }

    private static func restored(_ folder: URL) throws -> (phone: TestPhone, copies: [Copy]) {
        let phone = try TestPhone(folder)
        return (phone, try phone.copies())
    }

    @Test(arguments: [BackupMode.replace, .merge], Circumstance.allCases)
    func anImportWhoseCommitFailedDoesNotComeBack(_ mode: BackupMode, _ circumstance: Circumstance) async throws {
        try await TemporaryFolder.use { folder in
            await #expect(processExitsWith: .signal(SIGKILL)) {
                [folder = folder as URL, isReplace = (mode == .replace) as Bool, circumstance = circumstance as Circumstance] in
                try await Self.applyAndDie(isReplace ? .replace : .merge, circumstance, in: folder)
            }
            let (phone, copies) = try Self.restored(folder)
            #expect(copies == Self.before)
            #expect(try phone.marker() == CopyID.text(TestPhone.marker))
            #expect(phone.safetyBackupNames().count == (mode == .replace ? 1 : 0))
            #expect(try await phone.user.writer.read { try Int.fetchOne($0, sql: "PRAGMA user_version") } == 7)
        }
    }

    /// A kill can come before the apply can do anything about its commit. Then the import does
    /// take effect, and the safety backup is what undoes a replace.
    @Test func aReplaceThatComesBackLeftItsSafetyBackup() async throws {
        try await TemporaryFolder.use { folder in
            await #expect(processExitsWith: .signal(SIGKILL)) { [folder = folder as URL] in
                FillingDisk.install()
                let (phone, file, preview) = try await Self.phone(.replace, in: folder)
                _ = try await phone.service.applyBackup(file, preview: preview, progress: nil) {
                    if $0 == .commit { FillingDisk.fill { dieAsIfKilled() } }
                }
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
