// The backup a replace saves first, and what a replace that fails or is canceled leaves (design,
// Decision 8).
import Foundation
import GRDB
import GrimoireData
import System
import Testing
@testable import GrimoirePortability

@Suite(.timeLimit(.minutes(5))) struct SafetyBackupTests {
    private typealias Phone = TestPhone
    private static let marker = TestPhone.marker, otherMarker = TestPhone.otherMarker
    private static let first = "grimoire-safety-20261208T101530Z.grimoirebackup"

    /// The name of a backup made at that time of 12/8/2026.
    private static func name(_ time: String, _ suffix: Int? = nil) -> String {
        "grimoire-safety-20261208T\(time)Z\(suffix.map { "-\($0)" } ?? "").grimoirebackup"
    }

    /// The name it has until it is checked.
    private static func unfinishedName(_ time: String, _ suffix: Int? = nil) -> String {
        name(time, suffix).replacingOccurrences(of: ".grimoirebackup", with: ".unfinished")
    }

    /// Text in several spellings, a print no catalog holds, and values only a restore writes.
    private static let before: [Copy] = {
        var copies = (1...4).map { Phone.copy($0, notes: "note \($0)", minutes: $0) }
        copies[0].name = "Cafe\u{301} \u{1F600} \"quoted\" \\ \u{2028}."
        copies[1].name = "Caf\u{E9}"
        copies[1].catalogPrintID = UUID(uuidString: "ffffffff-ffff-4fff-8fff-ffffffffffff")
        copies[2].finish = .unknown
        copies[2].setCode = nil
        copies[2].collectorNumber = nil
        copies[3].game = "pokemon"
        copies[3].insertedAt = Timestamp.date(from: "0001-01-01T00:00:00Z")!
        return copies
    }()

    /// Deletes copies 1 and 2, updates 3, creates 5, and moves the account.
    private static let replacement = Phone.file([Phone.copy(3), before[3], Phone.copy(5)], account: otherMarker)

    private static func phone(_ folder: URL, following account: UUID? = marker) throws -> Phone {
        let phone = try Phone(folder)
        try phone.store(before, following: account)
        return phone
    }

    private static func replace(
        _ phone: Phone, before: @escaping @Sendable (BackupApplyStep) throws -> Void
    ) async throws -> BackupApplyOutcome {
        try await phone.service.applyBackup(
            replacement, preview: try await phone.preview(replacement, .replace), progress: nil, before: before)
    }

    private static func put(_ names: [String], in phone: Phone) throws {
        try FileManager.default.createDirectory(at: phone.safetyBackups, withIntermediateDirectories: true)
        for name in names { try Data(name.utf8).write(to: phone.safetyBackups.appending(path: name)) }
    }

    // What is saved

    @Test(arguments: [marker, nil])
    func aReplaceSavesTheCollectionBeforeItWritesAnything(_ account: UUID?) async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder, following: account)
            let contents = try phone.contents()
            let file = phone.safetyBackups.appending(path: Self.first)
            let unfinished = phone.safetyBackups.appending(path: Self.unfinishedName("101530"))
            let steps = Recorder<BackupApplyStep>(), saved = Recorder<Data>()
            let outcome = try await Self.replace(phone) { step in
                steps.append(step)
                // Until it is checked, the file has no name that counts as a backup.
                if step == .nameSafetyBackup { #expect(phone.safetyBackupNames() == [unfinished.lastPathComponent]) }
                if step == .synchronizeSafetyBackup || step == .delete { #expect(phone.safetyBackupNames() == [Self.first]) }
                if step == .delete {
                    saved.append(try Data(contentsOf: file))
                    #expect(try phone.contents() == contents)
                }
            }
            guard case .applied(let applied) = outcome else {
                Issue.record("\(outcome)")
                return
            }
            #expect(applied.safetyBackupURL?.path(percentEncoded: false) == file.path(percentEncoded: false))
            #expect(steps.values.map { "\($0)" } == [
                "saveSafetyBackup(GrimoirePortability.BackupFileStep.create)", "saveSafetyBackup(GrimoirePortability.BackupFileStep.write)",
                "saveSafetyBackup(GrimoirePortability.BackupFileStep.synchronize)",
                "saveSafetyBackup(GrimoirePortability.BackupFileStep.close)", "\(BackupApplyStep.checkSafetyBackup(unfinished))",
                "nameSafetyBackup", "synchronizeSafetyBackup", "delete", "update", "create", "followAccount", "commit",
            ])
            #expect(saved.values == [BackupWriter.encode(Self.before, exportedAt: Phone.now, source: "ios", account: account)])
            #expect(try Data(contentsOf: file) == saved.values.first)

            let document = BackupReader.read(try Data(contentsOf: file))
            #expect(document.header?.exportedAt == "2026-12-08T10:15:30Z")
            #expect(document.rows.count == 4)
            #expect(zip(document.rows, Self.before).allSatisfy { Copy.isSame($0.copy, $1) })
        }
    }

    /// `account` is followed before the first replace, which moves the phone to another one.
    @Test(arguments: [marker, nil])
    func aSafetyBackupBringsTheCollectionAndTheAccountBack(_ account: UUID?) async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder, following: account)
            let contents = try phone.contents()
            let applied = try await phone.apply(Self.replacement, .replace)
            #expect(try phone.marker() == CopyID.text(Self.otherMarker))
            #expect(try phone.contents() != contents)

            let saved = try Data(contentsOf: try #require(applied.safetyBackupURL))
            try await phone.apply(saved, .replace)
            #expect(try phone.contents() == contents)
            #expect(try phone.marker() == account.map(CopyID.text))
            #expect(phone.safetyBackupNames() == [Self.name("101530", 2), Self.first])
        }
    }

    @Test func anEmptyCollectionIsSavedToo() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            let applied = try await phone.apply(Self.replacement, .replace)
            let document = BackupReader.read(try Data(contentsOf: try #require(applied.safetyBackupURL)))
            #expect(document.fileIssue == nil)
            #expect(document.header?.copyCount == 0)
        }
    }

    @Test func aMergeSavesNone() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            let applied = try await phone.apply(Self.replacement, .merge)
            #expect(applied.safetyBackupURL == nil)
            #expect(!FileManager.default.fileExists(atPath: phone.safetyBackups.path(percentEncoded: false)))
        }
    }

    @Test func nothingElseWritesWhileTheBackupIsChecked() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            let other = try DatabaseQueue(path: folder.appending(path: "user.sqlite").path(percentEncoded: false))
            let refused = Recorder<ResultCode?>()
            let outcome = try await Self.replace(phone) { step in
                guard case .checkSafetyBackup = step else { return }
                do {
                    try other.write { try $0.execute(sql: "UPDATE copies SET notes = 'late'") }
                    refused.append(nil)
                } catch let error as DatabaseError { refused.append(error.resultCode) }
            }
            #expect(refused.values == [.SQLITE_BUSY])
            guard case .applied = outcome else {
                Issue.record("\(outcome)")
                return
            }
        }
    }

    // Names

    @Test func aNameInUseGetsTheNextSuffix() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            try Self.put([Self.first], in: phone)
            // A folder holds the second name.
            try FileManager.default.createDirectory(
                at: phone.safetyBackups.appending(path: Self.name("101530", 2)), withIntermediateDirectories: true)
            for suffix in 3...4 {
                let applied = try await phone.apply(Self.replacement, .replace)
                #expect(applied.safetyBackupURL?.lastPathComponent == Self.name("101530", suffix))
            }
            #expect(phone.safetyBackupNames().count == 4)
            #expect(try Data(contentsOf: phone.safetyBackups.appending(path: Self.first)) == Data(Self.first.utf8))
        }
    }

    @Test func noFreeNameStopsTheReplace() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            let contents = try phone.contents()
            let names = [Self.first] + (2...99).map { Self.name("101530", $0) }
            try Self.put(names, in: phone)
            #expect(try await Self.isSafetyBackupFailed(Self.replace(phone) { _ in }))
            #expect(try phone.contents() == contents)
            #expect(phone.safetyBackupNames() == names.sorted())
            for name in names { #expect(try Data(contentsOf: phone.safetyBackups.appending(path: name)) == Data(name.utf8)) }
        }
    }

    @Test func theLastNameOfASecondIsUsedAndNoneAfterIt() throws {
        try TemporaryFolder.use { folder in
            let backups = SafetyBackups(directory: folder)
            for number in 1...98 {
                try Data("old".utf8).write(to: folder.appending(path: Self.name("101530", number == 1 ? nil : number)))
            }
            let names = { try FileManager.default.contentsOfDirectory(atPath: folder.path(percentEncoded: false)).count }
            #expect(try backups.save(Self.before, account: nil, at: Phone.now).lastPathComponent == Self.name("101530", 99))
            #expect(try names() == 99)
            #expect(throws: SafetyBackupError.noFreeName) { try backups.save(Self.before, account: nil, at: Phone.now) }
            #expect(try names() == 99)
        }
    }

    /// A name taken between the check and the renaming is left alone too.
    @Test func aNameTakenAtTheLastMomentIsNotOverwritten() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            let outcome = try await Self.replace(phone) { if $0 == .nameSafetyBackup { try Self.put([Self.first], in: phone) } }
            guard case .applied(let applied) = outcome else {
                Issue.record("\(outcome)")
                return
            }
            #expect(applied.safetyBackupURL?.lastPathComponent == Self.name("101530", 2))
            #expect(try Data(contentsOf: phone.safetyBackups.appending(path: Self.first)) == Data(Self.first.utf8))
        }
    }

    // On the disk itself

    @Test func theFileThenItsFolderReachTheDisk() throws {
        try TemporaryFolder.use { folder in
            let directory = folder.appending(path: "Safety Backups", directoryHint: .isDirectory)
            let synchronized = Recorder<String>()
            var backups = SafetyBackups(directory: directory)
            backups.synchronize = { descriptor in
                var path = [CChar](repeating: 0, count: Int(MAXPATHLEN))
                #expect(fcntl(descriptor.rawValue, F_GETPATH, &path) != -1)
                let url = URL(filePath: String(decoding: path.prefix { $0 != 0 }.map(UInt8.init(bitPattern:)), as: UTF8.self))
                let names = try FileManager.default.contentsOfDirectory(atPath: directory.path(percentEncoded: false))
                synchronized.append("\(url.lastPathComponent): \(names)")
                // By then the file has every byte.
                if url.pathExtension == "unfinished" { #expect(BackupReader.read(try Data(contentsOf: url)).rows.count == 4) }
            }
            _ = try backups.save(Self.before, account: nil, at: Phone.now)
            #expect(synchronized.values == [
                "\(Self.unfinishedName("101530")): [\"\(Self.unfinishedName("101530"))\"]", "Safety Backups: [\"\(Self.first)\"]",
                "\(folder.lastPathComponent): [\"\(Self.first)\"]",
            ])

            struct Refused: Error {}
            backups.synchronize = { _ in throw Refused() }
            #expect(throws: Refused.self) { try backups.save(Self.before, account: nil, at: Phone.now) }
            #expect(try FileManager.default.contentsOfDirectory(atPath: directory.path(percentEncoded: false)) == [Self.first])
        }
    }

    /// `fsync` alone leaves the bytes in the drive's own cache.
    @Test func aDriveThatCannotFlushItsCacheGetsAPlainSynchronize() throws {
        func calls(_ failure: CInt?, plainFailure: CInt? = nil) -> (calls: [String], error: Errno?) {
            var calls: [String] = []
            func answer(_ name: String, _ failure: CInt?) -> CInt {
                calls.append(name)
                guard let failure else { return 0 }
                errno = failure
                return -1
            }
            do {
                try FileDescriptor(rawValue: -1).synchronizeToDisk(full: { _ in answer("full", failure) }, plain: { _ in answer("plain", plainFailure) })
                return (calls, nil)
            } catch { return (calls, error as? Errno) }
        }
        #expect(calls(nil) == (["full"], nil))
        for unsupported in [ENOTSUP, EOPNOTSUPP, ENOTTY, EINVAL] { #expect(calls(unsupported) == (["full", "plain"], nil)) }
        #expect(calls(ENOTSUP, plainFailure: EIO) == (["full", "plain"], .ioError))
        for failure in [EIO, ENOSPC] { #expect(calls(failure) == (["full"], Errno(rawValue: failure))) }
    }

    // A backup that cannot be saved, or is not what it should be

    private static func isSafetyBackupFailed(_ outcome: BackupApplyOutcome) -> Bool {
        if case .safetyBackupFailed(let details) = outcome { return !details.isEmpty }
        return false
    }

    @Test(arguments: [BackupFileStep.create, .write, .synchronize, .close])
    func aBackupThatCannotBeWrittenStopsTheReplace(_ failing: BackupFileStep) async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            let contents = try phone.contents()
            let outcome = try await Self.replace(phone) { if $0 == .saveSafetyBackup(failing) { throw FixtureError("injected") } }
            #expect(outcome == .safetyBackupFailed("injected"))
            #expect(try phone.contents() == contents)
            #expect(phone.safetyBackupNames().isEmpty)
        }
    }

    @Test(arguments: [BackupApplyStep.nameSafetyBackup, .synchronizeSafetyBackup])
    func aBackupThatCannotBeNamedOrKeptStopsTheReplace(_ failing: BackupApplyStep) async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            let contents = try phone.contents()
            let outcome = try await Self.replace(phone) { if $0 == failing { throw FixtureError("injected") } }
            #expect(outcome == .safetyBackupFailed("injected"))
            #expect(try phone.contents() == contents)
            #expect(phone.safetyBackupNames().isEmpty)
        }
    }

    @Test func aSafetyBackupsFolderThatCannotBeMadeStopsTheReplace() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            let contents = try phone.contents()
            try Data("a file".utf8).write(to: folder.appending(path: "Documents"))
            #expect(try await Self.isSafetyBackupFailed(Self.replace(phone) { _ in }))
            #expect(try phone.contents() == contents)
        }
    }

    /// What the disk gives back in place of what was written.
    enum ReadBack: CaseIterable {
        case nothing, notABackup, cutShort, rowError, otherAccount, noAccount, respelledNote, otherTimestamp, clearedPrint, oneCopyLess,
             oneCopyMore, otherOrder

        func bytes(_ written: Data) -> Data? {
            func encoded(_ change: (inout [Copy]) -> Void) -> Data {
                var copies = SafetyBackupTests.before
                change(&copies)
                return BackupWriter.encode(copies, exportedAt: Phone.now, source: "ios", account: SafetyBackupTests.marker)
            }
            func replacing(_ text: String, _ other: String) -> Data {
                Data(String(decoding: written, as: UTF8.self).replacingOccurrences(of: text, with: other).utf8)
            }
            switch self {
            case .nothing: return nil
            case .notABackup: return Data("{}".utf8)
            case .cutShort: return written.dropLast(10)
            case .rowError: return replacing(#""finish":"unknown""#, #""finish":"shiny""#)
            case .otherAccount: return replacing(CopyID.text(SafetyBackupTests.marker), CopyID.text(SafetyBackupTests.otherMarker))
            case .noAccount: return replacing(#""\#(CopyID.text(SafetyBackupTests.marker))""#, "null")
            // Equal to the stored name in Swift's eyes.
            case .respelledNote: return encoded { $0[1].name = "Cafe\u{301}" }
            case .otherTimestamp: return encoded { $0[3].updatedAt += 1 }
            case .clearedPrint: return encoded { $0[1].catalogPrintID = nil }
            case .oneCopyLess: return encoded { $0.removeLast() }
            case .oneCopyMore: return encoded { $0.append(Phone.copy(9)) }
            case .otherOrder:
                var lines = String(decoding: written, as: UTF8.self).components(separatedBy: "\n")
                lines.swapAt(1, 2)
                return Data(lines.joined(separator: "\n").utf8)
            }
        }
    }

    @Test(arguments: ReadBack.allCases)
    func aBackupThatReadsBackOtherwiseStopsTheReplace(_ readBack: ReadBack) async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            try Self.put([Self.name("090000")], in: phone)
            let contents = try phone.contents()
            let outcome = try await Self.replace(phone) { step in
                guard case .checkSafetyBackup(let url) = step else { return }
                let written = try Data(contentsOf: url)
                #expect(readBack.bytes(written) != written)
                try FileManager.default.removeItem(at: url)
                try readBack.bytes(written)?.write(to: url)
            }
            #expect(Self.isSafetyBackupFailed(outcome), "\(outcome)")
            #expect(try phone.contents() == contents)
            #expect(phone.safetyBackupNames() == [Self.name("090000")])
        }
    }

    /// Such a file has no copies and no account, just as the collection does.
    @Test func anUnreadableBackupOfAnEmptyCollectionStopsTheReplace() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            let outcome = try await Self.replace(phone) { step in
                if case .checkSafetyBackup(let url) = step { try Data("{}".utf8).write(to: url) }
            }
            #expect(Self.isSafetyBackupFailed(outcome), "\(outcome)")
            #expect(try phone.copies().isEmpty)
            #expect(phone.safetyBackupNames().isEmpty)
        }
    }

    // A replace that ends after the backup was saved

    /// Backups already there, more than are kept.
    private static let older = (1...7).map { name("09000\($0)") }

    private static func expectUntouched(_ phone: Phone, _ contents: [String], saved: [String] = []) throws {
        #expect(try phone.contents() == contents)
        #expect(phone.safetyBackupNames() == older + saved)
        // The writer is free again.
        try phone.execute("UPDATE copies SET notes = notes")
    }

    private static let writingSteps: [BackupApplyStep] = [.delete, .update, .create, .followAccount, .commit]

    @Test(arguments: writingSteps)
    func aFailureAtAnyWriteLeavesEverythingAsItWas(_ failing: BackupApplyStep) async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            try Self.put(Self.older, in: phone)
            let contents = try phone.contents()
            await #expect(throws: FixtureError.self) {
                try await Self.replace(phone) { if $0 == failing { throw FixtureError("injected") } }
            }
            try Self.expectUntouched(phone, contents)
        }
    }

    /// Once the commit has started, the safety backup stays: `FailedCommitTests` shows why.
    @Test(arguments: [
        .saveSafetyBackup(.create), .saveSafetyBackup(.write), .saveSafetyBackup(.close), .nameSafetyBackup, .synchronizeSafetyBackup,
    ] + writingSteps)
    func aCancellationAtAnyStepLeavesEverythingAsItWas(_ canceled: BackupApplyStep) async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            try Self.put(Self.older, in: phone)
            let contents = try phone.contents()
            let (reached, continuation) = AsyncStream<Void>.makeStream()
            let resumed = DispatchSemaphore(value: 0)
            let replace = Task {
                defer { continuation.finish() }
                return try await Self.replace(phone) { step in
                    guard step == canceled else { return }
                    continuation.yield()
                    #expect(resumed.wait(timeout: .now() + 60) == .success)
                }
            }
            for await _ in reached { break }
            replace.cancel()
            resumed.signal()
            await #expect(throws: CancellationError.self) { try await replace.value }
            try Self.expectUntouched(phone, contents, saved: canceled == .commit ? [Self.first] : [])
        }
    }

    /// Fails the commit itself, or cancels a task once the commit is done.
    private final class CommitObserver: TransactionObserver {
        let willCommit: () throws -> Void, didCommit: () -> Void
        init(willCommit: @escaping () throws -> Void = {}, didCommit: @escaping () -> Void = {}) {
            (self.willCommit, self.didCommit) = (willCommit, didCommit)
        }
        func observes(eventsOfKind eventKind: DatabaseEventKind) -> Bool { false }
        func databaseDidChange(with event: DatabaseEvent) {}
        func databaseWillCommit() throws { try willCommit() }
        func databaseDidCommit(_ db: Database) { didCommit() }
        func databaseDidRollback(_ db: Database) {}
    }

    @Test func aFailedCommitKeepsTheSafetyBackup() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            try Self.put(Self.older, in: phone)
            let contents = try phone.contents()
            phone.user.writer.add(
                transactionObserver: CommitObserver(willCommit: { throw FixtureError("injected") }), extent: .nextTransaction)
            await #expect(throws: FixtureError.self) { try await Self.replace(phone) { _ in } }
            try Self.expectUntouched(phone, contents, saved: [Self.first])
        }
    }

    /// SQLite itself may end the transaction when the disk is full.
    @Test func aFullDatabaseLeavesEverythingAsItWas() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            try Self.put(Self.older, in: phone)
            let contents = try phone.contents()
            let file = Phone.file((10...3_000).map { Phone.copy($0, notes: String(repeating: "n", count: 250)) }, account: nil)
            let preview = try await phone.preview(file, .replace)
            try await phone.user.writer.writeWithoutTransaction { try $0.execute(sql: "PRAGMA max_page_count = 60") }
            do {
                let outcome = try await phone.service.applyBackup(file, preview: preview, progress: nil)
                Issue.record("\(outcome)")
            } catch let error as DatabaseError {
                #expect(error.resultCode == .SQLITE_FULL)
            }
            try Self.expectUntouched(phone, contents)
        }
    }

    @Test func aCancellationAfterTheCommitIsAnAppliedReplace() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            let preview = try await phone.preview(Self.replacement, .replace)
            let (committed, continuation) = AsyncStream<Void>.makeStream()
            let resumed = DispatchSemaphore(value: 0)
            phone.user.writer.add(
                transactionObserver: CommitObserver(didCommit: {
                    continuation.yield()
                    _ = resumed.wait(timeout: .now() + 60)
                }), extent: .nextTransaction)
            let replace = Task {
                defer { continuation.finish() }
                return try await phone.service.applyBackup(Self.replacement, preview: preview, progress: nil)
            }
            for await _ in committed { break }
            replace.cancel()
            resumed.signal()
            guard case .applied(let applied) = try await replace.value else {
                Issue.record("not applied")
                return
            }
            #expect(phone.safetyBackupNames() == [try #require(applied.safetyBackupURL).lastPathComponent])
            #expect(try phone.copies().map(\.id) == [3, 4, 5].map(Phone.id))
        }
    }

    // Which are kept

    @Test func theNewestFiveAreKept() async throws {
        try await TemporaryFolder.use { folder in
            let seconds = Recorder<Int>()
            let phone = try Phone(folder, now: { Phone.now.addingTimeInterval(Double(seconds.values.count)) })
            try phone.store(Self.before, following: nil)
            for _ in 1...7 {
                try await phone.apply(Self.replacement, .replace)
                seconds.append(1)
            }
            #expect(phone.safetyBackupNames() == (2...6).map { Self.name("10153\($0)") })
        }
    }

    @Test func theOldestByTimeThenNumberGoesFirstAndOtherNamesStay() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            let backups = [Self.name("101529", 99), Self.first] + [2, 3, 9, 10].map { Self.name("101530", $0) }
            let others = [
                "notes.txt", "grimoire-2026-12-08.grimoirebackup", Self.name("101529", 1), Self.name("101529", 0), Self.name("101529", 100),
                "grimoire-safety-20261208T101529Z-02.grimoirebackup", "grimoire-safety-20261208T101529Z-.grimoirebackup",
                "grimoire-safety-20261208T101529Z.grimoirebackup.txt", "grimoire-safety-20261208T101529Z copy.grimoirebackup",
                "Grimoire-safety-20261208T101529Z-3.grimoirebackup", "my grimoire-safety-20261208T101529Z.grimoirebackup",
                "grimoire-safety-20261208t101529z.grimoirebackup", "grimoire-safety-20261308T101529Z.grimoirebackup",
                "grimoire-safety-20260230T101529Z.grimoirebackup", "grimoire-safety-20261208T101529Z.grimoirebackup\u{301}",
                "grimoire-safety-2026120\u{FF18}T101529Z.grimoirebackup", "grimoire-safety-20261208T101529Z.json",
            ]
            try Self.put(backups + others, in: phone)
            // A folder of the oldest name, with a file in it.
            let inner = phone.safetyBackups.appending(path: "\(Self.name("080000"))/inner.txt")
            try FileManager.default.createDirectory(at: inner.deletingLastPathComponent(), withIntermediateDirectories: true)
            try Data("inner".utf8).write(to: inner)

            // The first free name is …-4, older than -9 and -10.
            let applied = try await phone.apply(Self.replacement, .replace)
            #expect(applied.safetyBackupURL?.lastPathComponent == Self.name("101530", 4))
            let kept = [2, 3, 4, 9, 10].map { Self.name("101530", $0) }
            #expect(Set(phone.safetyBackupNames()).symmetricDifference(kept + others + [Self.name("080000")]) == [])
            #expect(FileManager.default.fileExists(atPath: inner.path(percentEncoded: false)))
        }
    }

    /// The new backup takes the first free number, which is not the highest. The five highest stay,
    /// and the new one with them when it is not among them.
    @Test(arguments: [([1, 2, 3, 9, 10, 11, 12], 4, [4, 9, 10, 11, 12]), ([2, 3, 9, 10, 11, 12], 1, [1, 3, 9, 10, 11, 12])])
    func backupsOfOneSecondGoByNumber(_ numbers: [Int], _ new: Int, _ kept: [Int]) async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            func name(_ number: Int) -> String { Self.name("101530", number == 1 ? nil : number) }
            try Self.put(numbers.map(name), in: phone)
            let applied = try await phone.apply(Self.replacement, .replace)
            #expect(applied.safetyBackupURL?.lastPathComponent == name(new))
            #expect(Set(phone.safetyBackupNames()).symmetricDifference(kept.map(name)) == [])
        }
    }

    /// A kill during a save leaves its file cut short under a name that does not count.
    @Test func unfinishedBackupsPushOutNoneAndGoAfterACommit() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            let good = (1...4).map { Self.name("09000\($0)") }
            let unfinished = [
                Self.unfinishedName("090005"), Self.unfinishedName("090006"), Self.unfinishedName("090007", 2),
                Self.unfinishedName("090008"), Self.unfinishedName("101530"),
            ]
            let others = [
                "notes.unfinished", Self.unfinishedName("090005", 1), Self.unfinishedName("090005", 100), "\(Self.unfinishedName("090005")).txt",
                "Grimoire-safety-20261208T090005Z-3.unfinished",
            ]
            try Self.put(good + unfinished + others, in: phone)
            await #expect(throws: FixtureError.self) {
                try await Self.replace(phone) { if $0 == .delete { throw FixtureError("injected") } }
            }
            #expect(phone.safetyBackupNames() == (good + unfinished + others).sorted())
            try await phone.apply(Self.replacement, .merge)
            #expect(phone.safetyBackupNames() == (good + unfinished + others).sorted())

            try await phone.apply(Self.replacement, .replace)
            #expect(phone.safetyBackupNames() == (good + [Self.first] + others).sorted())
        }
    }

    #if os(macOS)
    @Test(arguments: [1, 2, 3])
    func aKillDuringASaveLeavesNoBackupThatCounts(_ step: Int) async throws {
        try await TemporaryFolder.use { folder in
            await #expect(processExitsWith: .signal(SIGKILL)) { [folder = folder as URL, step = step as Int] in
                _ = try await Self.replace(try Self.phone(folder)) { reached in
                    switch (step, reached) {
                    case (1, .saveSafetyBackup(.synchronize)), (2, .checkSafetyBackup), (3, .nameSafetyBackup): dieAsIfKilled()
                    default: break
                    }
                }
            }
            let phone = try Phone(folder)
            #expect(phone.safetyBackupNames() == [Self.unfinishedName("101530")])
            #expect(try phone.copies().count == 4)
            try await phone.apply(Self.replacement, .replace)
            #expect(phone.safetyBackupNames() == [Self.first])
        }
    }
    #endif

    /// The clock was set back, so the new backup looks like the oldest.
    @Test func theBackupJustSavedIsNeverDeleted() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            let newer = (1...6).map { Self.name("11000\($0)") }
            try Self.put(newer, in: phone)
            let applied = try await phone.apply(Self.replacement, .replace)
            #expect(applied.safetyBackupURL?.lastPathComponent == Self.first)
            #expect(phone.safetyBackupNames() == [Self.first] + newer.dropFirst())
        }
    }

    @Test func aBackupThatCannotBeDeletedDoesNotFailTheReplace() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            try Self.put(Self.older, in: phone)
            let locked = phone.safetyBackups.appending(path: Self.older[0]).path(percentEncoded: false)
            try FileManager.default.setAttributes([.immutable: true], ofItemAtPath: locked)
            defer { try? FileManager.default.setAttributes([.immutable: false], ofItemAtPath: locked) }
            try await phone.apply(Self.replacement, .replace)
            #expect(try phone.copies().map(\.id) == [3, 4, 5].map(Phone.id))
            #expect(phone.safetyBackupNames() == [Self.older[0]] + Self.older.suffix(4) + [Self.first])
        }
    }

    @Test func aFolderThatCannotBeListedDoesNotFailTheReplace() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            try Self.put(Self.older, in: phone)
            let path = phone.safetyBackups.path(percentEncoded: false)
            defer { try? FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: path) }
            _ = try await Self.replace(phone) {
                if $0 == .commit { try FileManager.default.setAttributes([.posixPermissions: 0o300], ofItemAtPath: path) }
            }
            try FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: path)
            #expect(phone.safetyBackupNames() == Self.older + [Self.first])
        }
    }
}
