// The export on a user database in a file, a pool whose reads see one snapshot as they do on the
// device (design, Decision 5).
import Foundation
import GRDB
import GrimoireCollection
import GrimoireData
import Testing
@testable import GrimoirePortability

@Suite(.timeLimit(.minutes(5))) struct ExportServiceTests {
    private static let marker = "34c20e5a-40f3-57e0-a0e4-35661196b308"
    private static let otherMarker = "3b1d2b13-2bd2-5ff1-a617-f0965d150e2c"
    /// 2026-12-08T23:59:59.75Z
    private static let now = Date(timeIntervalSince1970: 1_796_774_399.75)
    private static let time = Date(timeIntervalSince1970: 1_780_308_000)

    private struct Phone {
        let user: UserDatabase, service: CollectionPortability, exports: URL

        init(_ folder: URL, inMemory: Bool = false, now: @escaping @Sendable () -> Date = { ExportServiceTests.now }) throws {
            user = try inMemory ? .inMemory() : UserDatabase(url: folder.appending(path: "user.sqlite"))
            exports = folder.appending(path: "Exports", directoryHint: .isDirectory)
            service = CollectionPortability(
                user: user, catalog: try FixturePrintCatalog(folder: BackupContract.folder),
                collection: CollectionService(user: user, catalog: EffectiveCatalog(catalog: nil, user: nil)),
                safetyBackupDirectory: folder.appending(path: "Safety Backups", directoryHint: .isDirectory),
                exportDirectory: exports, now: now)
        }

        func insert(_ copies: [Copy]) throws {
            try user.writer.write { db in for copy in copies { try copy.insert(db) } }
        }

        func follow(_ marker: String?) throws {
            try user.writer.write { db in try FollowedAccount.write(marker.flatMap(CopyID.parse), in: db) }
        }

        func exportedNames() throws -> [String] {
            try FileManager.default.contentsOfDirectory(atPath: exports.path(percentEncoded: false))
        }
    }

    private static func copy(_ number: Int, print: UUID? = nil) throws -> Copy {
        Copy(
            id: try #require(UUID(uuidString: BackupText.id(number))), name: "Card \(number)", setCode: "STA",
            collectorNumber: nil, catalogPrintID: print, finish: .foil, notes: nil, insertedAt: time, updatedAt: time)
    }

    /// The exported file as the backup reader reads it, which must find nothing wrong.
    private static func document(_ export: BackupExport) throws -> BackupDocument {
        let document = BackupReader.read(try Data(contentsOf: export.fileURL))
        #expect(document.fileIssue == nil)
        #expect(document.rows.allSatisfy { $0.error == nil })
        return document
    }

    // What is written

    @Test func everyCopyIsWrittenInOrderWithTheFollowedAccount() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            // An id with letters sorts last; the print is in no catalog.
            var last = try Self.copy(0, print: UUID(uuidString: "ffffffff-ffff-4fff-8fff-ffffffffffff"))
            last.id = try #require(UUID(uuidString: "fabcdef0-0000-4000-8000-000000000000"))
            let copies = try (1...1_203).map { try Self.copy($0) } + [last]
            try phone.insert(copies.shuffled())
            try phone.follow(Self.marker)

            let export = try await phone.service.exportBackup(progress: nil)
            #expect(export.copyCount == 1_204)
            #expect(export.fileURL == phone.exports.appending(path: "grimoire-2026-12-08.grimoirebackup"))
            #expect(Timestamp.string(from: export.exportedAt) == "2026-12-08T23:59:59Z")
            #expect(export.exportedAt.timeIntervalSince1970 == 1_796_774_399)
            // The writer's own bytes are held to the shared goldens in BackupWriterTests.
            #expect(try Data(contentsOf: export.fileURL)
                == BackupWriter.encode(copies, exportedAt: Self.now, source: "ios", account: CopyID.parse(Self.marker)))
            let document = try Self.document(export)
            #expect(document.header?.source == "ios")
            #expect(document.header?.exportedAt == "2026-12-08T23:59:59Z")
            #expect(document.header?.account.map(CopyID.text) == Self.marker)
            #expect(document.rows.compactMap(\.copyID) == CopyID.ordered(copies.map(\.id)))
        }
    }

    @Test(arguments: [false, true])
    func anEmptyCollectionThatFollowsNoAccountIsExported(inMemory: Bool) async throws {
        try await TemporaryFolder.use { folder in
            let export = try await Phone(folder, inMemory: inMemory).service.exportBackup(progress: nil)
            #expect(export.copyCount == 0)
            let text = try String(contentsOf: export.fileURL, encoding: .utf8)
            #expect(text.hasSuffix(#""source":"ios","account":null,"copies":["# + "\n]}\n"))
        }
    }

    /// Nothing is normalized again on the way out.
    @Test func storedValuesAreWrittenAsStored() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            try await phone.user.writer.write { db in
                try db.execute(
                    sql: """
                        INSERT INTO copies (id, game, name, set_code, collector_number, catalog_print_id, finish, condition, notes,
                          inserted_at, updated_at)
                        VALUES (?, 'mtg', ?, 'STA', ' 1', NULL, 'etched', 'damaged', ' ', '0001-01-01T00:00:00Z', '9999-12-31T23:59:59Z')
                        """,
                    arguments: [BackupText.id(1), " e\u{301} "])
            }
            let export = try await phone.service.exportBackup(progress: nil)
            let text = try String(contentsOf: export.fileURL, encoding: .utf8)
            let line = #"{"id":"\#(BackupText.id(1))","game":"mtg","name":" e\#u{301} ","set_code":"STA","collector_number":" 1","#
                + #""catalog_print_id":null,"finish":"etched","condition":"damaged","notes":" ","#
                + #""inserted_at":"0001-01-01T00:00:00Z","updated_at":"9999-12-31T23:59:59Z"}"#
            #expect(PortabilityText.isSame(text.components(separatedBy: "\n").dropFirst().first, line))
        }
    }

    // One snapshot

    @Test func whatIsWrittenAfterTheReadStartsDoesNotAppear() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            #expect(phone.user.writer is DatabasePool)
            try phone.insert([Self.copy(2)])
            try phone.follow(Self.marker)
            let changes = Recorder<Bool>()
            let hooks = CollectionPortability.ExportHooks(afterReadStarts: {
                // Another task commits while the export's read is open.
                let done = DispatchSemaphore(value: 0)
                Task.detached {
                    defer { done.signal() }
                    do {
                        try phone.insert([Self.copy(1), Self.copy(3)])
                        try phone.follow(Self.otherMarker)
                        changes.append(true)
                    } catch { Issue.record(error) }
                }
                #expect(done.wait(timeout: .now() + 60) == .success)
            })
            let export = try await phone.service.exportBackup(progress: nil, hooks: hooks)
            #expect(changes.values == [true])
            #expect(export.copyCount == 1)
            let first = try Self.document(export)
            #expect(first.rows.compactMap(\.copyID).map(CopyID.text) == [BackupText.id(2)])
            #expect(first.header?.account.map(CopyID.text) == Self.marker)

            let next = try Self.document(try await phone.service.exportBackup(progress: nil))
            #expect(next.rows.count == 3)
            #expect(next.header?.account.map(CopyID.text) == Self.otherMarker)
        }
    }

    /// The one copy always has the followed account's id, and each commit changes both.
    @Test func theAccountAndTheCopiesAreAlwaysOfOneCommit() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            let template = try Self.copy(1)
            @Sendable func change() throws {
                try phone.user.writer.write { db in
                    var copy = template
                    copy.id = UUID()
                    try db.execute(sql: "DELETE FROM copies")
                    try copy.insert(db)
                    try FollowedAccount.write(copy.id, in: db)
                }
            }
            try change()
            let writer = Task.detached {
                while !Task.isCancelled { try change() }
            }
            var accounts = Set<UUID>()
            for _ in 0..<200 {
                let document = try Self.document(try await phone.service.exportBackup(progress: nil))
                let account = try #require(document.header?.account)
                #expect(document.rows.map(\.copyID) == [account])
                accounts.insert(account)
            }
            writer.cancel()
            try await writer.value
            // The writer did commit between exports.
            #expect(accounts.count > 1)
        }
    }

    // Progress

    @Test func progressStartsAtNoneAndComesEvery500Copies() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            try phone.insert((1...1_700).map { try Self.copy($0) })
            let reports = Recorder<PortabilityProgress>()
            _ = try await phone.service.exportBackup { reports.append($0) }
            #expect(reports.values == [0, 500, 1_000, 1_500].map { PortabilityProgress(phase: .exporting, done: $0, total: 1_700) })
        }
    }

    @Test func aSmallCollectionStillShowsItsTotal() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            try phone.insert([Self.copy(1), Self.copy(2)])
            let reports = Recorder<PortabilityProgress>()
            _ = try await phone.service.exportBackup { reports.append($0) }
            #expect(reports.values == [PortabilityProgress(phase: .exporting, done: 0, total: 2)])
        }
    }

    // The exports folder

    @Test func anExportEmptiesTheFolderFirst() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            let first = try await phone.service.exportBackup(progress: nil)
            try Data("old".utf8).write(to: phone.exports.appending(path: ".hidden"))
            try FileManager.default.createDirectory(at: phone.exports.appending(path: "folder/inner"), withIntermediateDirectories: true)
            try phone.insert([Self.copy(1)])
            let second = try await phone.service.exportBackup(progress: nil)
            #expect(second.fileURL == first.fileURL)
            #expect(try Self.document(second).rows.count == 1)
            #expect(try phone.exportedNames() == ["grimoire-2026-12-08.grimoirebackup"])
        }
    }

    @Test func clearingExportsRemovesOnlyWhatIsInTheFolder() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            // No export was made yet.
            try phone.service.clearExports()
            _ = try await phone.service.exportBackup(progress: nil)
            try phone.service.clearExports()
            #expect(try phone.exportedNames().isEmpty)
            #expect(FileManager.default.fileExists(atPath: folder.appending(path: "user.sqlite").path()))
        }
    }

    @Test func anExportFolderThatCannotBeReadFails() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            try Data("a file".utf8).write(to: folder.appending(path: "Exports"))
            #expect(throws: (any Error).self) { try phone.service.clearExports() }
            await #expect(throws: (any Error).self) { try await phone.service.exportBackup(progress: nil) }
        }
    }

    // One export at a time

    /// How the export that holds the folder ends.
    enum Ending: CaseIterable { case success, failure, cancellation }

    @Test(arguments: Ending.allCases)
    func aSecondExportOrAClearIsRefusedUntilTheFirstEnds(_ ending: Ending) async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            try phone.insert([Self.copy(1)])
            let (reached, continuation) = AsyncStream<Void>.makeStream()
            let resumed = DispatchSemaphore(value: 0)
            let hooks = CollectionPortability.ExportHooks(beforeFileStep: { step in
                guard step == .synchronize else { return }
                continuation.yield()
                #expect(resumed.wait(timeout: .now() + 60) == .success)
                if ending == .failure { throw FixtureError("injected") }
            })
            let first = Task { try await phone.service.exportBackup(progress: nil, hooks: hooks) }
            for await _ in reached { break }

            let names = try phone.exportedNames()
            #expect(names.count == 1)
            let reports = Recorder<PortabilityProgress>()
            for _ in 1...2 {
                await #expect(throws: ExportInProgressError.self) {
                    try await phone.service.exportBackup { reports.append($0) }
                }
                #expect(throws: ExportInProgressError.self) { try phone.service.clearExports() }
            }
            #expect(reports.values.isEmpty)
            #expect(try phone.exportedNames() == names)

            if ending == .cancellation { first.cancel() }
            resumed.signal()
            switch ending {
            case .success: #expect(try Self.document(try await first.value).rows.count == 1)
            case .failure: await #expect(throws: FixtureError.self) { try await first.value }
            case .cancellation: await #expect(throws: CancellationError.self) { try await first.value }
            }
            #expect(try phone.exportedNames().count == (ending == .success ? 1 : 0))

            try phone.service.clearExports()
            #expect(try phone.exportedNames().isEmpty)
            #expect(try Self.document(try await phone.service.exportBackup(progress: nil)).rows.count == 1)
        }
    }

    /// The folder fails before the read starts.
    @Test func anExportRunsAfterOneThatCouldNotUseItsFolder() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            let file = folder.appending(path: "Exports")
            try Data("a file".utf8).write(to: file)
            await #expect(throws: CocoaError.self) { try await phone.service.exportBackup(progress: nil) }
            try FileManager.default.removeItem(at: file)
            #expect(try await phone.service.exportBackup(progress: nil).copyCount == 0)
        }
    }

    // Failures

    @Test(arguments: [BackupFileStep.create, .write, .synchronize, .close])
    func aFailedWriteSurfacesAndLeavesNoFile(_ step: BackupFileStep) async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            try phone.insert([Self.copy(1)])
            // The export before it is gone too.
            _ = try await phone.service.exportBackup(progress: nil)
            let hooks = CollectionPortability.ExportHooks(beforeFileStep: { if $0 == step { throw FixtureError("injected") } })
            await #expect(throws: FixtureError.self) { try await phone.service.exportBackup(progress: nil, hooks: hooks) }
            #expect(try phone.exportedNames().isEmpty)
        }
    }

    @Test(arguments: [(BackupFileStep.create, 1), (.write, 2), (.synchronize, 1)])
    func aCanceledExportThrowsAndLeavesNoFile(_ step: BackupFileStep, _ occurrence: Int) async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            try phone.insert((1...2_500).map { try Self.copy($0) })
            let steps = Recorder<BackupFileStep>()
            let (reached, continuation) = AsyncStream<Void>.makeStream()
            let canceled = DispatchSemaphore(value: 0)
            let hooks = CollectionPortability.ExportHooks(beforeFileStep: { current in
                steps.append(current)
                guard current == step, steps.values.count(where: { $0 == step }) == occurrence else { return }
                continuation.yield()
                #expect(canceled.wait(timeout: .now() + 60) == .success)
            })
            let export = Task { try await phone.service.exportBackup(progress: nil, hooks: hooks) }
            for await _ in reached { break }
            export.cancel()
            canceled.signal()
            await #expect(throws: CancellationError.self) { try await export.value }
            #expect(try phone.exportedNames().isEmpty)
        }
    }

    /// Values the table's checks let through that no copy can hold.
    @Test(arguments: [
        ("id", "zzzzzzzz-zzzz-zzzz-zzzz-zzzzzzzzzzzz"), ("catalog_print_id", "00000000000000000000000000000000000z"),
        ("finish", "shiny"), ("condition", "poor"), ("inserted_at", "2026-02-30T00:00:00Z"), ("updated_at", "2026-01-01T24:00:00Z"),
    ])
    func aStoredValueThatCannotBeReadFailsTheExport(_ column: String, _ value: String) async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            try phone.insert([Self.copy(1), Self.copy(2)])
            try await phone.user.writer.write { db in
                try db.execute(
                    sql: "PRAGMA ignore_check_constraints = ON; UPDATE copies SET \(column) = ? WHERE id = ?",
                    arguments: [value, BackupText.id(2)])
            }
            await #expect(throws: UnreadableStoredValue(column: column)) { try await phone.service.exportBackup(progress: nil) }
            #expect(try phone.exportedNames().isEmpty)
        }
    }

    @Test(arguments: [
        "", "null", "34c20e5a", "34C20E5A-40F3-57E0-A0E4-35661196B308", " 34c20e5a-40f3-57e0-a0e4-35661196b308",
        "00000000-0000-0000-0000-000000000000",
    ])
    func aStoredAccountThatCannotBeReadIsNeverNoAccount(_ value: String) async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            try await phone.user.writer.write { db in
                try db.execute(sql: "INSERT INTO app_state (key, value) VALUES ('backup_account', ?)", arguments: [value])
            }
            await #expect(throws: UnreadableStoredValue(column: "backup_account")) {
                try await phone.service.exportBackup(progress: nil)
            }
            #expect(try phone.exportedNames().isEmpty)
        }
    }

    // The followed account

    @Test func theFollowedAccountIsOneLowerCaseRow() throws {
        let user = try UserDatabase.inMemory()
        let marker = try #require(CopyID.parse(Self.marker)), other = try #require(CopyID.parse(Self.otherMarker))
        try user.writer.write { db in
            func stored() throws -> [String] { try String.fetchAll(db, sql: "SELECT value FROM app_state WHERE key = 'backup_account'") }
            try db.execute(sql: "INSERT INTO app_state (key, value) VALUES ('catalog_sha256', 'kept')")
            #expect(try FollowedAccount.read(db) == nil)
            try FollowedAccount.write(marker, in: db)
            #expect(try stored() == [Self.marker])
            #expect(try FollowedAccount.read(db) == marker)
            try FollowedAccount.write(other, in: db)
            #expect(try stored() == [Self.otherMarker])
            try FollowedAccount.write(nil, in: db)
            #expect(try stored().isEmpty)
            #expect(try FollowedAccount.read(db) == nil)
            #expect(try String.fetchAll(db, sql: "SELECT value FROM app_state") == ["kept"])
        }
    }

    @Test func theFollowedAccountIsRolledBackWithItsTransaction() throws {
        let user = try UserDatabase.inMemory()
        #expect(throws: FixtureError.self) {
            try user.writer.write { db in
                try FollowedAccount.write(CopyID.parse(Self.marker), in: db)
                throw FixtureError("injected")
            }
        }
        #expect(try user.writer.read { try FollowedAccount.read($0) } == nil)
    }
}
