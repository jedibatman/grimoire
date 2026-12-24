// Opening a backup from Files, AirDrop, or the share sheet (design, Decision 11): it shows the
// file's preview and imports nothing, leaves the file alone, and never shows one file's preview
// for another. Also the launch's clearing of the last export. That the system hands a file to
// `.onOpenURL` cannot be tested here.
import Foundation
import GRDB
import GrimoireCollection
import GrimoireData
import GrimoirePortability
import Synchronization
import SwiftUI
import Testing
import UIKit

@testable import Grimoire

@MainActor
struct FileOpeningTests {
    /// An app over the bundled catalog and an empty collection in memory, whose folders are all
    /// inside `folder`.
    @MainActor private struct Setup {
        let folder: ScratchFolder
        let database: UserDatabase
        let appModel: AppModel
        let model: PortabilityModel

        var exports: URL { folder.url.appending(path: "Exports") }
        var safetyBackups: URL { folder.url.appending(path: "Safety Backups") }

        init(files: ImportFileReader = ImportFileReader(), catalogOpens: Bool = true, collectionOpens: Bool = true) throws {
            let folder = try ScratchFolder()
            let database = try UserDatabase.inMemory()
            self.folder = folder
            self.database = database
            appModel = try Fixture.appModel(
                catalog: { if catalogOpens { try .bundled() } else { throw Fixture.Failure() } },
                userDatabase: { if collectionOpens { database } else { throw UserDatabaseError.unreadable } },
                eventLog: { try Fixture.eventLog() }, exportDirectory: folder.url)
            model = PortabilityModel(
                appModel: appModel, files: files, safetyBackupDirectory: folder.url.appending(path: "Safety Backups"))
        }

        func file(_ name: String, holding data: Data) throws -> URL {
            let url = folder.url.appending(path: name)
            try data.write(to: url)
            return url
        }

        func copyCount() async throws -> Int {
            try await database.writer.read { db in try Int.fetchOne(db, sql: "SELECT COUNT(*) FROM copies") ?? -1 }
        }
    }

    /// Holds the read of the file with one name until it is let go.
    private final class HeldRead: Sendable {
        private let gate = DispatchSemaphore(value: 0)
        private let state = Mutex((started: false, ended: false, canceled: false))
        let name: String

        init(_ name: String) { self.name = name }

        var started: Bool { state.withLock { $0.started } }
        var ended: Bool { state.withLock { $0.ended } }
        /// Whether the read had been canceled by the time it was let go.
        var canceled: Bool { state.withLock { $0.canceled } }
        func release() { gate.signal() }

        /// A reader whose read of that file answers its bytes even once it is canceled.
        var reader: ImportFileReader {
            .spy(FileSteps(), contents: { [self] url, _, isCanceled in
                let data = try Data(contentsOf: url)
                if url.lastPathComponent == name {
                    state.withLock { $0.started = true }
                    _ = gate.wait(timeout: .now() + 10)
                    let canceled = isCanceled()
                    state.withLock { $0 = (started: true, ended: true, canceled: canceled) }
                }
                return data
            })
        }
    }

    private static func previewed(_ model: PortabilityModel) -> (preview: BackupPreview, data: Data)? {
        guard case .preview(let preview, let data) = model.backupImport?.stage else { return nil }
        return (preview, data)
    }

    private static func isReading(_ model: PortabilityModel) -> Bool {
        if case .reading = model.backupImport?.stage { true } else { false }
    }

    // MARK: One file

    @Test func anOpenedBackupShowsItsPreviewAndImportsNothing() async throws {
        let setup = try Setup()
        let backup = try BackupFixture.data("merge-before")
        let file = try setup.file("grimoire-2026-12-08.grimoirebackup", holding: backup)

        setup.model.openFile(file)
        #expect(Self.isReading(setup.model))
        try await waitUntil { Self.previewed(setup.model) != nil }

        let shown = try #require(Self.previewed(setup.model))
        let copies = BackupReader.read(backup).copiesRead
        #expect(copies > 0)
        #expect(shown.data == backup)
        #expect(shown.preview.plan.mode == .merge)
        #expect(shown.preview.plan.complete)
        #expect(shown.preview.plan.totals.copiesToCreate == copies)
        #expect(try await setup.copyCount() == 0)
        #expect(!FileManager.default.fileExists(atPath: setup.safetyBackups.path))

        setup.model.closeBackupImport()
        #expect(setup.model.backupImport == nil)
        #expect(try await setup.copyCount() == 0)
    }

    @Test(arguments: [true, false])
    func anOpenedFileIsReadInsideTheScopeTheSystemGrants(_ grantsScope: Bool) async throws {
        let steps = FileSteps()
        let setup = try Setup(files: .spy(steps, grantsScope: grantsScope))
        setup.model.openFile(try setup.file("a.grimoirebackup", holding: BackupFixture.data("empty")))
        try await waitUntil { Self.previewed(setup.model) != nil }
        let read: [FileSteps.Step] = [.start, .facts, .coordinate, .read(maxBytes: 67_108_865, onMainThread: false)]
        #expect(steps.all == read + (grantsScope ? [.stop] : []))
    }

    @Test func anOpenedFileIsLeftAsItWas() async throws {
        let setup = try Setup()
        let backup = try BackupFixture.data("merge-before")
        let file = try setup.file("a.grimoirebackup", holding: backup)
        let date = Date(timeIntervalSince1970: 1_700_000_000)
        try FileManager.default.setAttributes([.modificationDate: date], ofItemAtPath: file.path)

        setup.model.openFile(file)
        try await waitUntil { Self.previewed(setup.model) != nil }
        setup.model.closeBackupImport()

        #expect(try Data(contentsOf: file) == backup)
        #expect(try FileManager.default.attributesOfItem(atPath: file.path)[.modificationDate] as? Date == date)
        #expect(try FileManager.default.contentsOfDirectory(atPath: setup.folder.url.path) == ["a.grimoirebackup"])
    }

    @Test func anythingButABackupIsIgnored() async throws {
        let steps = FileSteps()
        let setup = try Setup(files: .spy(steps))
        for name in ["cards.csv", "MORE.CSV", "notes.txt", "backup"] {
            setup.model.openFile(try setup.file(name, holding: BackupFixture.data("empty")))
            #expect(setup.model.backupImport == nil, "\(name)")
        }
        setup.model.openFile(try #require(URL(string: "https://example.org/a.grimoirebackup")))
        #expect(setup.model.backupImport == nil)
        #expect(steps.all.isEmpty)
    }

    @Test(arguments: ["backup.json", "backup.txt"])
    func aRenamedBackupThatTheReaderChoosesIsPreviewed(_ name: String) async throws {
        let setup = try Setup()
        setup.model.openBackup(try setup.file(name, holding: BackupFixture.data("merge-before")))
        try await waitUntil { Self.previewed(setup.model) != nil }
        #expect(Self.previewed(setup.model)?.preview.plan.fileIssue == nil)
    }

    // MARK: Files that cannot be previewed

    private static func problem(_ model: PortabilityModel) -> ImportFileProblem? {
        if case .refused(let problem) = model.backupImport?.stage { problem } else { nil }
    }

    private static func isDownloading(_ model: PortabilityModel) -> Bool {
        if case .downloading = model.backupImport?.stage { true } else { false }
    }

    @Test(arguments: [true, false])
    func anOversizedFileIsRefusedWithoutADownload(_ isDownloaded: Bool) async throws {
        let steps = FileSteps()
        let setup = try Setup(files: .spy(steps, facts: .init(size: 67_108_865, isDownloaded: isDownloaded)))
        setup.model.openFile(try setup.file("a.grimoirebackup", holding: BackupFixture.data("empty")))
        try await waitUntil { Self.problem(setup.model) != nil }
        #expect(Self.problem(setup.model) == .tooLarge)
        #expect(steps.all == [.start, .facts, .stop])
    }

    @Test func aDownloadShowsUntilTheFileIsHereAndThenItsPreview() async throws {
        let backup = try BackupFixture.data("merge-before")
        let setup = try Setup(files: .spy(FileSteps(), facts: .init(size: 10, isDownloaded: false)))
        let file = try setup.file("a.grimoirebackup", holding: backup)
        let writer = await HoldingWriter(file)
        setup.model.openFile(file)
        try await waitUntil { Self.isDownloading(setup.model) }
        writer.release()
        try await waitUntil { Self.previewed(setup.model) != nil }
        #expect(Self.previewed(setup.model)?.data == backup)
    }

    @Test(arguments: [true, false])
    func closingOrOpeningAnotherFileEndsAWaitingDownload(_ closes: Bool) async throws {
        let steps = FileSteps()
        let real = ImportFileReader()
        let ended = Mutex(false)
        let setup = try Setup(files: .spy(steps, facts: .init(size: 10, isDownloaded: false), coordinate: { url, body in
            defer { if url.lastPathComponent == "a.grimoirebackup" { ended.withLock { $0 = true } } }
            return try await real.coordinate(url, body)
        }))
        let file = try setup.file("a.grimoirebackup", holding: BackupFixture.data("empty"))
        let other = try setup.file("b.grimoirebackup", holding: BackupFixture.data("merge-before"))
        let writer = await HoldingWriter(file)
        defer { writer.release() }
        setup.model.openFile(file)
        try await waitUntil { Self.isDownloading(setup.model) && steps.all.contains(.coordinate) }
        if closes { setup.model.closeBackupImport() } else { setup.model.openFile(other) }
        try await waitUntil { ended.withLock { $0 } }        // while the writer still holds the file
        if closes {
            try await Task.sleep(for: .milliseconds(100))
            #expect(setup.model.backupImport == nil)
        } else {
            try await waitUntil { Self.previewed(setup.model) != nil }
        }
    }

    @Test func tryAgainReadsTheSameFileInsideANewScope() async throws {
        let steps = FileSteps()
        let real = ImportFileReader()
        let offline = Mutex(true)
        let setup = try Setup(files: .spy(steps, facts: .init(size: 10, isDownloaded: false), coordinate: { url, body in
            if offline.withLock({ $0 }) { throw URLError(.notConnectedToInternet) }
            return try await real.coordinate(url, body)
        }))
        let backup = try BackupFixture.data("merge-before")
        let file = try setup.file("a.grimoirebackup", holding: backup)
        setup.model.retryBackupImport()                      // nothing is open: does nothing
        #expect(setup.model.backupImport == nil)

        setup.model.openFile(file)
        try await waitUntil { Self.problem(setup.model) != nil }
        guard case .downloadFailed = Self.problem(setup.model) else {
            Issue.record("\(String(describing: setup.model.backupImport))")
            return
        }
        #expect(setup.model.backupImport?.url == file)
        offline.withLock { $0 = false }
        setup.model.retryBackupImport()
        try await waitUntil { Self.previewed(setup.model) != nil }
        #expect(Self.previewed(setup.model)?.data == backup)
        #expect(steps.all.count { $0 == .start } == 2)
        #expect(steps.all.count { $0 == .stop } == 2)
    }

    @Test func aCollectionThatCannotBeReadFails() async throws {
        let setup = try Setup()
        try setup.database.writer.close()
        setup.model.openFile(try setup.file("a.grimoirebackup", holding: BackupFixture.data("merge-before")))
        try await waitUntil { !Self.isReading(setup.model) }
        guard case .failed(let details) = setup.model.backupImport?.stage else {
            Issue.record("\(String(describing: setup.model.backupImport))")
            return
        }
        #expect(!details.isEmpty)
    }

    @Test(arguments: [(true, false), (false, true), (false, false)])
    func withoutACollectionOrACatalogTheFileIsNotRead(_ catalogOpens: Bool, _ collectionOpens: Bool) async throws {
        let steps = FileSteps()
        let setup = try Setup(files: .spy(steps), catalogOpens: catalogOpens, collectionOpens: collectionOpens)
        setup.model.openFile(try setup.file("a.grimoirebackup", holding: BackupFixture.data("empty")))
        guard case .unavailable(let shown) = setup.model.backupImport?.stage else {
            Issue.record("\(String(describing: setup.model.backupImport))")
            return
        }
        #expect(shown == (collectionOpens ? SettingsView.catalogProblem : AppTab.collectionUnavailable))
        #expect(steps.all.isEmpty)
        // An export needs only the collection.
        #expect((setup.model.portability != nil) == collectionOpens)
    }

    // MARK: A second file

    @Test func aFileOpenedWhileAnotherIsReadTakesItsPlace() async throws {
        let held = HeldRead("first.grimoirebackup")
        let setup = try Setup(files: held.reader)
        let second = try BackupFixture.data("merge-before")
        setup.model.openFile(try setup.file("first.grimoirebackup", holding: BackupFixture.data("empty")))
        try await waitUntil { held.started }
        let firstID = setup.model.backupImport?.id

        setup.model.openFile(try setup.file("second.grimoirebackup", holding: second))
        #expect(setup.model.backupImport?.id != firstID)
        try await waitUntil { Self.previewed(setup.model) != nil }
        held.release()
        try await waitUntil { held.ended }
        #expect(held.canceled)
        try await Task.sleep(for: .milliseconds(300))        // time for the first file to do harm
        #expect(Self.previewed(setup.model)?.data == second)
    }

    @Test func aFileOpenedOverAPreviewTakesItsPlace() async throws {
        let setup = try Setup()
        let second = try BackupFixture.data("merge-before")
        setup.model.openFile(try setup.file("first.grimoirebackup", holding: BackupFixture.data("empty")))
        try await waitUntil { Self.previewed(setup.model) != nil }
        let firstID = setup.model.backupImport?.id

        setup.model.openFile(try setup.file("second.grimoirebackup", holding: second))
        #expect(Self.isReading(setup.model))                 // the first preview is gone at once
        #expect(setup.model.backupImport?.id != firstID)
        try await waitUntil { Self.previewed(setup.model) != nil }
        #expect(Self.previewed(setup.model)?.data == second)
        #expect(try await setup.copyCount() == 0)
    }

    @Test func aClosedSheetStaysClosedWhenItsFileIsRead() async throws {
        let held = HeldRead("a.grimoirebackup")
        let setup = try Setup(files: held.reader)
        setup.model.openFile(try setup.file("a.grimoirebackup", holding: BackupFixture.data("empty")))
        try await waitUntil { held.started }
        setup.model.closeBackupImport()
        held.release()
        try await waitUntil { held.ended }
        #expect(held.canceled)
        try await Task.sleep(for: .milliseconds(300))
        #expect(setup.model.backupImport == nil)
    }

    @Test func aFileOpenedWhileAnImportIsSavedWaitsForItsEnd() async throws {
        let steps = FileSteps()
        let setup = try Setup(files: .spy(steps))
        let last = try BackupFixture.data("merge-before")
        setup.model.openFile(try setup.file("first.grimoirebackup", holding: BackupFixture.data("empty")))
        try await waitUntil { Self.previewed(setup.model) != nil }
        let firstID = setup.model.backupImport?.id

        let answer = try await setup.model.whileImporting {
            setup.model.openFile(try setup.file("second.grimoirebackup", holding: BackupFixture.data("empty")))
            setup.model.openFile(try setup.file("third.grimoirebackup", holding: last))
            try await Task.sleep(for: .milliseconds(100))
            #expect(setup.model.backupImport?.id == firstID)
            #expect(steps.reads == 1)
            #expect(setup.model.isImporting)
            setup.model.closeBackupImport()                  // as after a committed import
            return 7
        }
        #expect(answer == 7)
        #expect(!setup.model.isImporting)
        try await waitUntil { Self.previewed(setup.model) != nil }
        #expect(Self.previewed(setup.model)?.data == last)
        #expect(steps.reads == 2)

        // A failed import lets a waiting file through as well, and none waits twice.
        do {
            try await setup.model.whileImporting {
                setup.model.openFile(try setup.file("fourth.grimoirebackup", holding: last))
                throw Fixture.Failure()
            }
            Issue.record("The import did not fail")
        } catch is Fixture.Failure {}
        try await waitUntil { Self.previewed(setup.model) != nil }
        #expect(steps.reads == 3)
        await setup.model.whileImporting {}
        #expect(Self.previewed(setup.model) != nil)
        #expect(steps.reads == 3)
    }

    // MARK: Folders and launch

    @Test func safetyBackupsGoToDocumentsButNotUnderUITests() {
        let own = PortabilityModel.safetyBackupDirectory(uiTesting: false)
        #expect(own.lastPathComponent == "Safety Backups")
        #expect(own.deletingLastPathComponent().standardizedFileURL == URL.documentsDirectory.standardizedFileURL)
        #expect(PortabilityModel.safetyBackupDirectory(uiTesting: true).path.hasPrefix(FileManager.default.temporaryDirectory.path))
    }

    @Test func launchRemovesAnEarlierRunsExportOnce() async throws {
        let setup = try Setup()
        try FileManager.default.createDirectory(at: setup.exports, withIntermediateDirectories: true)
        let left = setup.exports.appending(path: "grimoire-2026-12-08.grimoirebackup")
        try Data("x".utf8).write(to: left)
        let other = try setup.file("other.jsonl", holding: Data("x".utf8))

        setup.model.launch()
        #expect(!FileManager.default.fileExists(atPath: left.path))
        #expect(FileManager.default.fileExists(atPath: other.path))

        // This run's export stays, whatever window appears later.
        let export = try await #require(setup.model.portability).exportBackup(progress: nil)
        #expect(export.fileURL.deletingLastPathComponent().lastPathComponent == "Exports")
        setup.model.launch()
        #expect(FileManager.default.fileExists(atPath: export.fileURL.path))
    }

    /// Shows a tab with the modifier in a window of its own.
    private static func window(_ model: PortabilityModel) throws -> (UIWindow, UIViewController) {
        let scene = try #require(UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }.first)
        let window = UIWindow(windowScene: scene)
        let host = UIHostingController(rootView: Text("Tab").portabilityFileOpening(model))
        window.rootViewController = host
        window.makeKeyAndVisible()
        return (window, host)
    }

    @Test func theModifierClearsExportsAndPresentsAnOpenedBackup() async throws {
        let setup = try Setup()
        let model = setup.model
        try FileManager.default.createDirectory(at: setup.exports, withIntermediateDirectories: true)
        let left = setup.exports.appending(path: "grimoire-2026-12-08.grimoirebackup")
        try Data("x".utf8).write(to: left)

        let (window, host) = try Self.window(model)
        defer { window.isHidden = true }
        try await waitUntil { !FileManager.default.fileExists(atPath: left.path) }
        #expect(host.presentedViewController == nil)

        model.openFile(try setup.file("a.grimoirebackup", holding: BackupFixture.data("merge-before")))
        try await waitUntil { host.presentedViewController != nil && Self.previewed(model) != nil }
        #expect(try await setup.copyCount() == 0)
        model.closeBackupImport()
        try await waitUntil { host.presentedViewController == nil }
    }

    @Test func aLaterWindowKeepsThisRunsExport() async throws {
        let setup = try Setup()
        let (first, _) = try Self.window(setup.model)
        try await Task.sleep(for: .milliseconds(200))
        first.isHidden = true
        let export = try await #require(setup.model.portability).exportBackup(progress: nil)

        let (second, _) = try Self.window(setup.model)
        defer { second.isHidden = true }
        try await Task.sleep(for: .milliseconds(200))
        #expect(FileManager.default.fileExists(atPath: export.fileURL.path))
    }
}
