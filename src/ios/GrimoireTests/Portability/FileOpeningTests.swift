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
        guard let preview = model.backupImport?.preview?.preview, let data = model.backupImport?.data else { return nil }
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
        try await waitAtLength { Self.previewed(setup.model) != nil }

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
        try await waitAtLength { Self.previewed(setup.model) != nil }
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
        try await waitAtLength { Self.previewed(setup.model) != nil }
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
        try await waitAtLength { Self.previewed(setup.model) != nil }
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
        try await waitAtLength { Self.problem(setup.model) != nil }
        #expect(Self.problem(setup.model) == .tooLarge)
        #expect(steps.all == [.start, .facts, .stop])
    }

    @Test func aDownloadShowsUntilTheFileIsHereAndThenItsPreview() async throws {
        let backup = try BackupFixture.data("merge-before")
        let setup = try Setup(files: .spy(FileSteps(), facts: .init(size: 10, isDownloaded: false)))
        let file = try setup.file("a.grimoirebackup", holding: backup)
        let writer = await HoldingWriter(file)
        setup.model.openFile(file)
        try await waitAtLength { Self.isDownloading(setup.model) }
        writer.release()
        try await waitAtLength { Self.previewed(setup.model) != nil }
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
        try await waitAtLength { Self.isDownloading(setup.model) && steps.all.contains(.coordinate) }
        if closes { setup.model.closeBackupImport() } else { setup.model.openFile(other) }
        try await waitAtLength { ended.withLock { $0 } }        // while the writer still holds the file
        if closes {
            try await Task.sleep(for: .milliseconds(100))
            #expect(setup.model.backupImport == nil)
        } else {
            try await waitAtLength { Self.previewed(setup.model) != nil }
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
        try await waitAtLength { Self.problem(setup.model) != nil }
        guard case .downloadFailed = Self.problem(setup.model) else {
            Issue.record("\(String(describing: setup.model.backupImport))")
            return
        }
        #expect(setup.model.backupImport?.url == file)
        offline.withLock { $0 = false }
        setup.model.retryBackupImport()
        try await waitAtLength { Self.previewed(setup.model) != nil }
        #expect(Self.previewed(setup.model)?.data == backup)
        #expect(steps.all.count { $0 == .start } == 2)
        #expect(steps.all.count { $0 == .stop } == 2)
    }

    @Test func aCollectionThatCannotBeReadFails() async throws {
        let setup = try Setup()
        try setup.database.writer.close()
        setup.model.openFile(try setup.file("a.grimoirebackup", holding: BackupFixture.data("merge-before")))
        try await waitAtLength { !Self.isReading(setup.model) }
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
        try await waitAtLength { held.started }
        let firstID = setup.model.backupImport?.id

        setup.model.openFile(try setup.file("second.grimoirebackup", holding: second))
        #expect(setup.model.backupImport?.id != firstID)
        try await waitAtLength { Self.previewed(setup.model) != nil }
        held.release()
        try await waitAtLength { held.ended }
        #expect(held.canceled)
        try await Task.sleep(for: .milliseconds(300))        // time for the first file to do harm
        #expect(Self.previewed(setup.model)?.data == second)
    }

    @Test func aFileOpenedOverAPreviewTakesItsPlace() async throws {
        let setup = try Setup()
        let second = try BackupFixture.data("merge-before")
        setup.model.openFile(try setup.file("first.grimoirebackup", holding: BackupFixture.data("empty")))
        try await waitAtLength { Self.previewed(setup.model) != nil }
        let firstID = setup.model.backupImport?.id

        setup.model.openFile(try setup.file("second.grimoirebackup", holding: second))
        #expect(Self.isReading(setup.model))                 // the first preview is gone at once
        #expect(setup.model.backupImport?.id != firstID)
        try await waitAtLength { Self.previewed(setup.model) != nil }
        #expect(Self.previewed(setup.model)?.data == second)
        #expect(try await setup.copyCount() == 0)
    }

    @Test func aClosedSheetStaysClosedWhenItsFileIsRead() async throws {
        let held = HeldRead("a.grimoirebackup")
        let setup = try Setup(files: held.reader)
        setup.model.openFile(try setup.file("a.grimoirebackup", holding: BackupFixture.data("empty")))
        try await waitAtLength { held.started }
        setup.model.closeBackupImport()
        held.release()
        try await waitAtLength { held.ended }
        #expect(held.canceled)
        try await Task.sleep(for: .milliseconds(300))
        #expect(setup.model.backupImport == nil)
    }

    /// A model that shows one preview, and the files that `whileImporting` tests open.
    private static func importing(_ steps: FileSteps) async throws -> (setup: Setup, second: URL, third: URL, last: Data) {
        let setup = try Setup(files: .spy(steps))
        let last = try BackupFixture.data("merge-before")
        setup.model.openFile(try setup.file("first.grimoirebackup", holding: BackupFixture.data("empty")))
        try await waitAtLength { previewed(setup.model) != nil }
        return (
            setup, try setup.file("second.grimoirebackup", holding: BackupFixture.data("empty")),
            try setup.file("third.grimoirebackup", holding: last), last
        )
    }

    @Test func aFileOpenedWhileAnImportIsSavedShowsAfterASuccess() async throws {
        let steps = FileSteps()
        let (setup, second, third, last) = try await Self.importing(steps)
        let model = setup.model
        let firstID = model.backupImport?.id
        let answer = await model.whileImporting {
            model.openFile(second)
            model.openFile(third)
            #expect(model.backupImport?.id == firstID)
            #expect(model.isImporting)
            model.closeBackupImport()                        // as after a committed import
            model.backupImportClosed()
            #expect(model.backupImport == nil)
            return 7
        }
        #expect(answer == 7)
        #expect(!model.isImporting)
        try await waitAtLength { Self.previewed(model) != nil }
        #expect(Self.previewed(model)?.data == last)
        #expect(steps.reads == 2)                            // the second was never read

        model.closeBackupImport()
        model.backupImportClosed()
        #expect(model.backupImport == nil)                   // none waits twice
    }

    @Test(arguments: [true, false])
    func aFailedOrStaleImportStaysOnScreenUntilItIsClosed(_ fails: Bool) async throws {
        let steps = FileSteps()
        let (setup, _, third, last) = try await Self.importing(steps)
        let model = setup.model
        let firstID = model.backupImport?.id
        do {
            try await model.whileImporting {
                model.openFile(third)
                if fails { throw Fixture.Failure() }
            }
            #expect(!fails)
        } catch is Fixture.Failure {}
        #expect(model.backupImport?.id == firstID)           // where its result shows
        #expect(steps.reads == 1)

        // Trying again leaves the other file waiting.
        await model.whileImporting {}
        model.retryBackupImport()
        try await waitAtLength { Self.previewed(model) != nil }
        #expect(model.backupImport?.url?.lastPathComponent == "first.grimoirebackup")

        model.closeBackupImport()
        #expect(model.backupImport == nil)                   // the sheet is still leaving
        model.backupImportClosed()
        try await waitAtLength { Self.previewed(model) != nil }
        #expect(Self.previewed(model)?.data == last)
    }

    @Test func aFileOpenedOverAResultReplacesTheOneThatWaited() async throws {
        let steps = FileSteps()
        let (setup, second, third, last) = try await Self.importing(steps)
        let model = setup.model
        await model.whileImporting { model.openFile(second) }
        model.openFile(third)
        try await waitAtLength { Self.previewed(model)?.data == last }
        model.closeBackupImport()
        model.backupImportClosed()
        #expect(model.backupImport == nil)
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

    /// Shows `content` with the modifier in a window of its own.
    private static func window(_ model: PortabilityModel, _ content: some View = Text("Tab")) throws -> UIWindow {
        let scene = try #require(UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }.first)
        let window = UIWindow(windowScene: scene)
        window.rootViewController = UIHostingController(rootView: content.portabilityFileOpening(model))
        window.makeKeyAndVisible()
        return window
    }

    private static func importWindows() -> [UIWindow] {
        UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }.flatMap(\.windows)
            .filter { $0 is BackupImportWindow && !$0.isHidden }
    }

    /// The Import Backup sheets on screen that are not on their way out.
    private static func importSheets() -> [UIViewController] {
        importWindows().compactMap { $0.rootViewController?.presentedViewController }.filter { !$0.isBeingDismissed }
    }

    /// A form whose field has the keyboard, which comes and goes with the key window.
    private struct TypingForm: View {
        @State private var text = ""
        @FocusState private var focused: Bool

        var body: some View {
            Form { TextField("Notes", text: $text).focused($focused) }
                .onAppear { focused = true }
        }
    }

    private static func firstResponder(in view: UIView?) -> UIView? {
        guard let view else { return nil }
        return view.isFirstResponder ? view : view.subviews.lazy.compactMap { firstResponder(in: $0) }.first
    }

    // One test, since two that show windows at once would see each other's.
    @Test(.keyWindow) func theModifierShowsAnOpenedBackupInAWindowOfItsOwn() async throws {
        let setup = try Setup()
        let model = setup.model
        try FileManager.default.createDirectory(at: setup.exports, withIntermediateDirectories: true)
        let left = setup.exports.appending(path: "grimoire-2026-12-08.grimoirebackup")
        try Data("x".utf8).write(to: left)
        let sheet = Binding.constant(true)
        let window = try Self.window(model, Text("Tab").sheet(isPresented: sheet) { TypingForm() })
        defer { window.isHidden = true }
        try await waitAtLength { !FileManager.default.fileExists(atPath: left.path) }
        try await waitAtLength { window.rootViewController?.presentedViewController != nil }
        let form = window.rootViewController?.presentedViewController
        try await waitAtLength { Self.firstResponder(in: form?.view) != nil }

        let first = try setup.file("a.grimoirebackup", holding: BackupFixture.data("empty"))
        let second = try setup.file("b.grimoirebackup", holding: BackupFixture.data("merge-before"))
        model.openFile(first)
        try await waitAtLength { Self.importSheets().count == 1 && Self.previewed(model) != nil }
        #expect(window.rootViewController?.presentedViewController === form)

        // A file opened at any moment while the sheet closes shows as well, in one window at a time.
        var mostWindows = 0
        for delay in [0, 50, 150, 300, 450, 600] {
            model.closeBackupImport()
            if delay > 0 { try await Task.sleep(for: .milliseconds(delay)) }
            model.openFile(second)
            try await waitAtLength {
                mostWindows = max(mostWindows, Self.importWindows().count)
                return Self.importSheets().count == 1 && Self.previewed(model) != nil
            }
            #expect(model.backupImport?.url == second)
            #expect(window.rootViewController?.presentedViewController === form)
        }

        // So does one opened while the reader swipes the sheet away: only the swiped file goes.
        for delay in [0, 50, 150, 300, 450, 600] {
            let swiped = try #require(Self.importSheets().first)
            try await waitAtLength { !swiped.isBeingPresented }
            swiped.dismiss(animated: true)                   // as the end of a swipe does
            if delay > 0 { try await Task.sleep(for: .milliseconds(delay)) }
            let next = model.backupImport?.url == second ? first : second
            model.openFile(next)
            try await waitAtLength {
                mostWindows = max(mostWindows, Self.importWindows().count)
                return Self.importSheets().first.map { $0 !== swiped } == true && Self.previewed(model) != nil
            }
            #expect(model.backupImport?.url == next, "After \(delay) ms")
            #expect(window.rootViewController?.presentedViewController === form)
        }

        #expect(mostWindows == 1)

        // One that waited for an import that failed shows once that import's sheet has closed.
        await model.whileImporting { model.openFile(first) }
        #expect(model.backupImport?.url == second)
        model.closeBackupImport()
        try await waitAtLength {
            model.backupImport?.url == first && Self.previewed(model) != nil && Self.importSheets().count == 1
        }

        model.closeBackupImport()
        try await waitAtLength { Self.importWindows().isEmpty }
        #expect(window.rootViewController?.presentedViewController === form)
        #expect(form?.isBeingDismissed == false)
        #expect(window.isKeyWindow)
        #expect(Self.firstResponder(in: form?.view) != nil)  // typing goes on where it was
        #expect(try await setup.copyCount() == 0)

        // Nothing is left of that window, and the next file gets a new one.
        model.openFile(first)
        try await waitAtLength { Self.importSheets().count == 1 && Self.previewed(model) != nil }
        model.closeBackupImport()
        try await waitAtLength { Self.importWindows().isEmpty }

        // A window that appears later clears nothing: this run's export may be on offer.
        let export = try await #require(model.portability).exportBackup(progress: nil)
        var appeared = false
        let later = try Self.window(model, Text("Tab").onAppear { appeared = true })
        defer { later.isHidden = true }
        try await waitAtLength { appeared }
        try await Task.sleep(for: .milliseconds(100))
        #expect(FileManager.default.fileExists(atPath: export.fileURL.path))
    }
}
