// The Import And Export screen's model (design, Decisions 5 to 9, 14, and 16, and Global
// Constraints, "Screens" and "Messages"): one export at a time, previews that change with the
// mode, imports that apply only the preview on screen and ask first where the design says so, and
// the usage events of each, in order. The files are the committed contract fixtures.
import Foundation
import GRDB
import GrimoireData
import GrimoireEvents
import GrimoirePortability
import Synchronization
import Testing

@testable import Grimoire

/// Opens once; one task waits for it.
private final class Gate: Sendable {
    private let (stream, continuation) = AsyncStream<Void>.makeStream()
    private let waiting = Mutex(false)

    var isWaiting: Bool { waiting.withLock { $0 } }
    func open() { continuation.finish() }
    func wait() async {
        waiting.withLock { $0 = true }
        for await _ in stream {}
    }
}

/// The app's catalog, which a test can hold, fail, or change between two reads.
private final class SteeredCatalog: PrintCatalog {
    struct Failure: Error {}

    private struct Steps {
        var reads = 0
        var beforeRead: @Sendable (Int) async throws -> Void = { _ in }
        var beforeOverlay: @Sendable () throws -> Void = {}
        var hidden: Set<UUID> = []
    }

    private let catalog: EffectivePrintCatalog
    private let steps = Mutex(Steps())

    init(_ catalog: EffectivePrintCatalog) { self.catalog = catalog }

    /// Runs before each read, numbered from 1 since this was called.
    func beforeRead(_ step: @escaping @Sendable (Int) async throws -> Void) {
        steps.withLock { ($0.reads, $0.beforeRead) = (0, step) }
    }
    /// Runs inside a backup's write transaction, before anything is written.
    func beforeOverlay(_ step: @escaping @Sendable () throws -> Void) { steps.withLock { $0.beforeOverlay = step } }
    /// From now on the catalog lacks these prints.
    func hide(_ ids: Set<UUID>) { steps.withLock { $0.hidden = ids } }

    private func read() async throws {
        let (count, step) = steps.withLock { steps in
            steps.reads += 1
            return (steps.reads, steps.beforeRead)
        }
        try await step(count)
    }

    private var hidden: Set<UUID> { steps.withLock { $0.hidden } }

    func prints(ids: Set<UUID>) async throws -> [UUID: PrintFacts] {
        try await read()
        return try await catalog.prints(ids: ids.subtracting(hidden))
    }

    func prints(setCodes: Set<String>) async throws -> [PrintFacts] {
        try await read()
        let hidden = hidden
        return try await catalog.prints(setCodes: setCodes).filter { !hidden.contains($0.id) }
    }

    func basePrints(ids: Set<UUID>) async throws -> [UUID: PrintFacts] {
        try await read()
        return try await catalog.basePrints(ids: ids.subtracting(hidden))
    }

    func applyingOverlay(to base: [UUID: PrintFacts], in db: Database) throws -> [UUID: PrintFacts] {
        try steps.withLock { $0.beforeOverlay }()
        return try catalog.applyingOverlay(to: base, in: db)
    }
}

@MainActor
struct PortabilityModelTests {
    nonisolated private static let owner = "34c20e5a-40f3-57e0-a0e4-35661196b308"

    /// An app over the bundled catalog and a collection in memory, whose folders are in `folder`.
    @MainActor private struct Setup {
        let folder: ScratchFolder
        let database: UserDatabase
        let log: EventLog
        let appModel: AppModel
        let prints: SteeredCatalog
        let model: PortabilityModel

        init(catalogOpens: Bool = true, collectionOpens: Bool = true, files: ImportFileReader = ImportFileReader()) throws {
            let folder = try ScratchFolder(), database = try UserDatabase.inMemory(), log = try Fixture.eventLog()
            self.folder = folder
            self.database = database
            self.log = log
            appModel = try Fixture.appModel(
                catalog: { if catalogOpens { try .bundled() } else { throw Fixture.Failure() } },
                userDatabase: { if collectionOpens { database } else { throw UserDatabaseError.unreadable } },
                eventLog: { log }, exportDirectory: folder.url)
            prints = SteeredCatalog(EffectivePrintCatalog(EffectiveCatalog(catalog: try .bundled(), user: database)))
            model = PortabilityModel(
                appModel: appModel, files: files, safetyBackupDirectory: folder.url.appending(path: "Safety Backups"),
                prints: prints)
        }

        var toast: String? { appModel.toasts.current?.message }

        func contract(_ path: String) throws -> URL {
            let source = URL(filePath: #filePath).deletingLastPathComponent().deletingLastPathComponent()
                .deletingLastPathComponent().deletingLastPathComponent()
            let copy = folder.url.appending(path: "\(UUID().uuidString)-\(path.split(separator: "/").last ?? "")")
            try FileManager.default.copyItem(at: source.appending(path: "contracts/\(path)"), to: copy)
            return copy
        }

        func backup(_ name: String) throws -> URL { try contract("collection-backup/v1/\(name).grimoirebackup") }
        func manaBox(_ name: String) throws -> URL { try contract("manabox-csv/v1/\(name).csv") }

        /// Fills the collection, and the followed account, with a backup's, recording nothing.
        func hold(_ name: String) async throws {
            let portability = try #require(model.portability)
            let data = try Data(contentsOf: backup(name))
            let preview = try await portability.previewBackup(data, mode: .replace, progress: nil)
            guard case .applied = try await portability.applyBackup(data, preview: preview, progress: nil) else {
                Issue.record("\(name) was not applied")
                return
            }
            try FileManager.default.removeItem(at: folder.url.appending(path: "Safety Backups"))
        }

        func follow(_ account: String?) async throws {
            try await database.writer.write { db in
                try db.execute(sql: "DELETE FROM app_state WHERE key = 'backup_account'")
                if let account {
                    try db.execute(sql: "INSERT INTO app_state (key, value) VALUES ('backup_account', ?)", arguments: [account])
                }
            }
        }

        func addCopy() async throws {
            try await database.writer.write { db in try Fixture.copy(printID: nil).insert(db) }
        }

        func copies() async throws -> [Copy] { try await Fixture.copies(database) }

        /// Each event's name and payload, oldest first. `elapsed_ms` is only checked not to be negative.
        func events() async throws -> [String] {
            try await Fixture.events(log).map { event in
                var payload = try Fixture.payload(event)
                if let elapsed = payload.removeValue(forKey: "elapsed_ms") as? Int { #expect(elapsed >= 0) }
                let members = payload.keys.sorted().map { key in
                    let value = payload[key]
                    if let number = value as? NSNumber, CFGetTypeID(number) == CFBooleanGetTypeID() {
                        return "\(key)=\(number.boolValue)"
                    }
                    return "\(key)=\(value ?? "")"
                }
                return "\(event.name) \(members.joined(separator: " "))"
            }
        }

        /// Opens the backup and waits for its merge preview.
        @discardableResult
        func open(_ url: URL, in mode: BackupMode = .merge) async throws -> BackupImportPreview {
            model.openBackup(url)
            try await waitAtLength { model.backupImport?.preview != nil }
            if mode == .replace {
                model.setBackupMode(.replace)
                try await waitAtLength { model.backupImport?.preview != nil }
            }
            return try #require(model.backupImport?.preview)
        }

        @discardableResult
        func openManaBox(_ url: URL) async throws -> ManaBoxImportPreview {
            model.openManaBox(url)
            try await waitAtLength { model.manaBoxImport?.preview != nil }
            return try #require(model.manaBoxImport?.preview)
        }

        var version: UUID { model.backupImport?.version ?? model.manaBoxImport?.version ?? UUID() }

        /// Taps the filled action, and yes when it asks.
        func importBackup() async {
            await model.importBackup(version)
            if let confirmation = model.backupImport?.confirmation { await model.confirmBackupImport(confirmation) }
        }
    }

    // MARK: Export

    @Test func anExportIsOfferedAnnouncedAndRecorded() async throws {
        let setup = try Setup()
        try await setup.hold("states/merge-before")
        #expect(await setup.model.exportBackup())
        let export = try #require(setup.model.export)
        #expect(export.copyCount == 5)
        #expect(FileManager.default.fileExists(atPath: export.fileURL.path))
        #expect(setup.toast == nil)                          // the file exporter would cover it
        setup.model.exporterClosed(nil)
        #expect(setup.toast == "Exported 5 copies.")
        #expect(!setup.model.isExporting)
        #expect(setup.model.exportProgress.text == nil)
        #expect(try await setup.events() == ["export_done item_count=5 kind=backup"])
    }

    @Test func aNewExportTakesTheLastOneAwayAndASecondIsRefused() async throws {
        let setup = try Setup()
        #expect(await setup.model.exportBackup())
        let first = try #require(setup.model.export)

        // The collection is busy, so the next export waits.
        let gate = DispatchSemaphore(value: 0), database = setup.database
        let busy = Task.detached { try await database.writer.write { _ in _ = gate.wait(timeout: .now() + 30) } }
        try await Task.sleep(for: .milliseconds(100))
        let second = Task { await setup.model.exportBackup() }
        try await waitAtLength { setup.model.isExporting }
        #expect(setup.model.export == nil)                   // its file is gone
        #expect(await setup.model.exportBackup() == false)
        #expect(setup.model.isExporting)
        #expect(setup.model.exportFailure == nil)
        gate.signal()
        try await busy.value
        #expect(await second.value)
        #expect(setup.model.export?.fileURL == first.fileURL)
        #expect(FileManager.default.fileExists(atPath: first.fileURL.path))
        #expect(try await setup.events().count == 2)
    }

    @Test func aCanceledExportIsNoFailure() async throws {
        let setup = try Setup()
        let gate = DispatchSemaphore(value: 0), database = setup.database
        let busy = Task.detached { try await database.writer.write { _ in _ = gate.wait(timeout: .now() + 30) } }
        try await Task.sleep(for: .milliseconds(100))
        let export = Task { await setup.model.exportBackup() }
        try await waitAtLength { setup.model.isExporting }
        export.cancel()
        gate.signal()
        try await busy.value
        #expect(await export.value == false)
        #expect(setup.model.exportFailure == nil)
        #expect(setup.model.export == nil)
        #expect(!setup.model.isExporting)
        #expect(setup.toast == nil)
        #expect(try await setup.events().isEmpty)
    }

    @Test func aFailedExportKeepsItsPathBehindDetails() async throws {
        let setup = try Setup()
        let exports = setup.folder.url.appending(path: "Exports")
        try Data("x".utf8).write(to: exports)                // a file where the folder goes
        #expect(await setup.model.exportBackup() == false)
        #expect(setup.model.exportFailure?.isEmpty == false)
        #expect(setup.model.export == nil)
        setup.model.exporterClosed(nil)
        #expect(setup.toast == nil)
        #expect(try await setup.events().isEmpty)

        try FileManager.default.removeItem(at: exports)
        #expect(await setup.model.exportBackup())            // Try Again
        #expect(setup.model.exportFailure == nil)
        #expect(setup.model.export?.copyCount == 0)
    }

    /// iOS drops a file exporter that is asked for while a file picker or a sheet is open.
    @Test func nothingElseOpensDuringAnExport() async throws {
        let setup = try Setup()
        #expect(setup.model.canImport)
        let gate = DispatchSemaphore(value: 0), database = setup.database
        let busy = Task.detached { try await database.writer.write { _ in _ = gate.wait(timeout: .now() + 30) } }
        try await Task.sleep(for: .milliseconds(100))
        let export = Task { await setup.model.exportBackup() }
        try await waitAtLength { setup.model.isExporting }
        #expect(!setup.model.canImport)
        gate.signal()
        try await busy.value
        #expect(await export.value)
        #expect(setup.model.canImport)
    }

    /// Another app can open a backup at any time, and its window would cover the file exporter.
    @Test func anExportIsOfferedOnceTheImportWindowIsClosed() async throws {
        let setup = try Setup()
        let model = setup.model, offer = ExportOffer()
        await offer.export(from: model)
        #expect(offer.shown?.copyCount == 0)                 // nothing was in the way

        try await setup.open(setup.backup("valid/minimal"))
        let next = Task { await offer.export(from: model) }
        try await waitAtLength { model.export != nil && !model.isExporting && offer.shown == nil }
        try await Task.sleep(for: .milliseconds(100))
        #expect(offer.shown == nil)
        model.cancelBackupImport()
        await next.value
        #expect(offer.shown != nil)
        #expect(setup.toast == nil)
        offer.closed()
        #expect(offer.shown == nil)
        #expect(setup.toast == nil)                          // iOS says what became of the file next
        model.exporterClosed(nil)
        #expect(setup.toast == "Exported 0 copies.")
    }

    @Test func aFileThatCouldNotBeSavedIsAFailure() async throws {
        let setup = try Setup()
        let model = setup.model
        await model.exportBackup()
        let export = try #require(model.export)
        model.exporterClosed(.failure(CocoaError(.fileWriteOutOfSpace)))
        #expect(model.exportFailure?.isEmpty == false)
        #expect(setup.toast == nil)
        #expect(model.export == export)                      // Share Backup may still work

        #expect(await model.exportBackup())                  // Try Again
        #expect(model.exportFailure == nil)
        model.exporterClosed(.success(setup.folder.url))
        #expect(model.exportFailure == nil)
        #expect(setup.toast == "Exported 0 copies.")
        #expect(try await setup.events() == ["export_done item_count=0 kind=backup", "export_done item_count=0 kind=backup"])
    }

    @Test(arguments: [CocoaError(.userCancelled), CancellationError()] as [any Error])
    func aFileExporterClosedWithoutSavingIsNoFailure(_ error: any Error) async throws {
        let setup = try Setup()
        await setup.model.exportBackup()
        setup.model.exporterClosed(.failure(error))
        #expect(setup.model.exportFailure == nil)
        #expect(setup.toast == "Exported 0 copies.")
    }

    /// Each ends in something of the system's that would keep the other's away.
    @Test func aBackupIsNotExportedWhileTheUsageLogIs() async throws {
        let setup = try Setup()
        let offer = ExportOffer()
        offer.isExportingLog = true
        await offer.export(from: setup.model)
        #expect(offer.shown == nil)
        #expect(setup.model.export == nil)
        #expect(try await setup.events().isEmpty)
        offer.isExportingLog = false
        await offer.export(from: setup.model)
        #expect(offer.shown != nil)
    }

    // MARK: Backup previews

    @Test func aMergeAndThenAReplaceArePreviewed() async throws {
        let setup = try Setup()
        try await setup.hold("states/merge-before")
        let merge = try await setup.open(setup.backup("valid/merge-actions")).plan.totals
        let merged: [Int] = [
            merge.copiesToCreate, merge.copiesToUpdate, merge.copiesUnchanged, merge.copiesKeptNewer, merge.copiesSkipped,
        ]
        #expect(merged == [1, 1, 2, 1, 0])
        #expect(setup.model.backupImport?.preview?.changes == 2)
        #expect(setup.model.backupImport?.mode == .merge)

        let mergeVersion = setup.version
        setup.model.setBackupMode(.replace)
        // What is on its way cannot be imported, nor can what was there before.
        #expect(setup.model.backupImport?.preview == nil)
        #expect(setup.model.backupImport?.lastPreview != nil)
        #expect(setup.version != mergeVersion)
        await setup.model.importBackup(mergeVersion)
        await setup.model.importBackup(setup.version)
        #expect(!setup.model.isImporting)
        try await waitAtLength { setup.model.backupImport?.preview != nil }
        let replace = try #require(setup.model.backupImport?.preview?.plan)
        #expect(replace.mode == .replace)
        let replaced: [Int] = [replace.totals.copiesToCreate, replace.totals.copiesToUpdate, replace.totals.copiesToDelete]
        #expect(replaced == [1, 3, 1])

        setup.model.cancelBackupImport()
        #expect(setup.model.backupImport == nil)
        #expect(try await setup.copies().count == 5)
        #expect(try await setup.events() == [
            "import_previewed complete=true file_issue=none item_count=5 kind=backup mode=merge",
            "import_previewed complete=true file_issue=none item_count=5 kind=backup mode=replace",
            "import_cancelled complete=true kind=backup mode=replace",
        ])
    }

    @Test func aSlowOlderPlanNeverReplacesANewerOne() async throws {
        let setup = try Setup()
        try await setup.hold("states/merge-before")
        try await setup.open(setup.backup("valid/merge-actions"))
        let gate = Gate()
        setup.prints.beforeRead { if $0 == 1 { await gate.wait() } }
        setup.model.setBackupMode(.replace)
        try await waitAtLength { gate.isWaiting }
        setup.model.setBackupMode(.merge)
        try await waitAtLength { setup.model.backupImport?.preview != nil }
        gate.open()
        try await Task.sleep(for: .milliseconds(300))        // time for the older plan to do harm
        #expect(setup.model.backupImport?.preview?.plan.mode == .merge)
        #expect(setup.model.backupImport?.mode == .merge)
        #expect(try await setup.events().count == 2)         // the replace was never shown
    }

    /// Also when the older plan does not notice that it was canceled.
    @Test func aPlanThatEndsAfterItsModeWasLeftNeverShows() async throws {
        struct Plain: ImportPreview {
            static let fileKind = ImportFileKind.backup, readingStatus: String? = nil
            let mode: ImportMode
            let isComplete = true, itemCount = 0, issueToken = ImportPreviewed.FileIssue?.some(.noIssue)
        }
        let setup = try Setup()
        let gate = Gate(), ended = Mutex(false)
        let file = FileImport<Plain>(try setup.backup("valid/minimal"), mode: .replace, files: ImportFileReader(), record: { _ in }) {
            _, mode, _ in
            if mode == .replace {
                await Task { await gate.wait() }.value
                ended.withLock { $0 = true }
            }
            return Plain(mode: mode)
        }
        file.prepare()
        try await waitAtLength { gate.isWaiting }
        file.prepare(in: .merge)
        try await waitAtLength { file.preview != nil }
        gate.open()
        try await waitAtLength { ended.withLock { $0 } }
        try await Task.sleep(for: .milliseconds(100))
        #expect(file.preview?.mode == .merge)
    }

    @Test func aModeChangeAndTryAgainUseTheBytesAlreadyRead() async throws {
        let steps = FileSteps()
        let setup = try Setup(files: .spy(steps))
        let file = try setup.backup("valid/minimal")
        setup.prints.beforeRead { if $0 == 2 { throw SteeredCatalog.Failure() } }
        try await setup.open(file)
        try FileManager.default.removeItem(at: file)
        setup.model.setBackupMode(.replace)
        try await waitAtLength { if case .failed = setup.model.backupImport?.stage { true } else { false } }
        setup.model.retryBackupImport()
        try await waitAtLength { setup.model.backupImport?.preview != nil }
        #expect(setup.model.backupImport?.preview?.plan.mode == .replace)
        #expect(steps.reads == 1)
    }

    @Test func issuesAreListedErrorsFirst() async throws {
        let setup = try Setup()
        let shown = try await setup.open(setup.backup("valid/row-errors"))
        let errors = shown.issues.filter(\.isError)
        #expect(errors.count == shown.plan.totals.copiesSkipped)
        #expect(errors.count > 30)
        #expect(shown.issues.first?.text == "Copy 1: This copy is not a JSON object.")
        #expect(shown.issues.map(\.id) == Array(shown.issues.indices))

        // Errors come before the warning of an earlier copy.
        let mixed = try Data(contentsOf: setup.backup("valid/print-not-in-catalog"))
        let text = try #require(String(data: mixed, encoding: .utf8)).replacing("\n]}", with: ",\n42\n]}")
        let file = setup.folder.url.appending(path: "mixed.grimoirebackup")
        try Data(text.utf8).write(to: file)
        let lines = try await setup.open(file).issues.map(\.text)
        #expect(lines.count >= 2)
        #expect(lines.first?.hasSuffix("This copy is not a JSON object.") == true)
        #expect(
            lines.last
                == "Copy 1: This print isn't in this iPhone's card catalog. The copy keeps its print and has no price here.")
    }

    @Test func rowErrorsBlockAReplace() async throws {
        let setup = try Setup()
        let shown = try await setup.open(setup.backup("valid/row-errors"), in: .replace)
        #expect(shown.plan.fileIssue == .rowErrorsBlockReplace)
        #expect(!shown.canImport)
        await setup.model.importBackup(setup.version)
        #expect(setup.model.backupImport?.confirmation == nil)
        #expect(try await setup.copies().isEmpty)
        #expect(try await setup.events().last
            == "import_previewed complete=false file_issue=row_errors_block_replace item_count=\(shown.itemCount) kind=backup mode=replace")
    }

    @Test func aRefusedFileIsPreviewedAndItsCloseRecorded() async throws {
        let setup = try Setup()
        try await setup.open(setup.backup("invalid/unsupported-format-other"))
        setup.model.cancelBackupImport()
        #expect(try await setup.events() == [
            "import_previewed complete=false file_issue=unsupported_format item_count=0 kind=backup mode=merge",
            "import_cancelled complete=false kind=backup mode=merge",
        ])
    }

    @Test func aFileOverTheLimitIsRecordedAsTooLarge() async throws {
        let setup = try Setup(files: .spy(FileSteps(), facts: .init(size: 67_108_865, isDownloaded: true)))
        setup.model.openBackup(try setup.backup("valid/minimal"))
        try await waitAtLength { if case .refused(.tooLarge) = setup.model.backupImport?.stage { true } else { false } }
        setup.model.cancelBackupImport()
        setup.model.openManaBox(try setup.manaBox("collection-export"))
        try await waitAtLength { if case .refused(.tooLarge) = setup.model.manaBoxImport?.stage { true } else { false } }
        setup.model.cancelManaBoxImport()
        #expect(try await setup.events() == [
            "import_previewed complete=false file_issue=file_too_large item_count=0 kind=backup mode=merge",
            "import_cancelled complete=false kind=backup mode=merge",
            "import_previewed complete=false file_issue=file_too_large item_count=0 kind=manabox_csv mode=add",
            "import_cancelled complete=false kind=manabox_csv mode=add",
        ])
    }

    @Test func aFileThatShowedNoPreviewRecordsNothing() async throws {
        let setup = try Setup()
        setup.model.openBackup(setup.folder.url.appending(path: "missing.grimoirebackup"))
        try await waitAtLength { if case .refused(.unreadable) = setup.model.backupImport?.stage { true } else { false } }
        setup.model.cancelBackupImport()

        // Closed while it is planned.
        let gate = Gate()
        setup.prints.beforeRead { _ in await gate.wait() }
        setup.model.openBackup(try setup.backup("valid/minimal"))
        try await waitAtLength { gate.isWaiting }
        setup.model.cancelBackupImport()
        gate.open()
        try await Task.sleep(for: .milliseconds(200))
        #expect(setup.model.backupImport == nil)
        #expect(try await setup.events().isEmpty)
    }

    @Test func aFileThePickerCouldNotGiveSaysSo() async throws {
        let setup = try Setup()
        setup.model.chooseBackup(.failure(SteeredCatalog.Failure()))
        setup.model.chooseManaBox(.failure(SteeredCatalog.Failure()))
        guard case .refused(.unreadable) = setup.model.backupImport?.stage,
              case .refused(.unreadable) = setup.model.manaBoxImport?.stage
        else {
            Issue.record("No problem is shown")
            return
        }
        setup.model.cancelManaBoxImport()
        setup.model.chooseBackup(.success(try setup.backup("valid/minimal")))
        try await waitAtLength { setup.model.backupImport?.preview != nil }
    }

    /// The mode of the preview that was on screen, not of the one that never came.
    @Test func closingDuringAModeChangeCancelsThePreviewLastShown() async throws {
        let setup = try Setup()
        try await setup.open(setup.backup("valid/minimal"))
        let gate = Gate()
        setup.prints.beforeRead { _ in await gate.wait() }
        setup.model.setBackupMode(.replace)
        try await waitAtLength { gate.isWaiting }
        setup.model.cancelBackupImport()
        gate.open()
        #expect(try await setup.events().last == "import_cancelled complete=true kind=backup mode=merge")
    }

    // MARK: Accounts

    /// The note, and what the replace confirmation adds, for a file, a mode, and a followed account.
    @Test(arguments: [
        ("valid/other-account", BackupMode.merge, nil, "This iPhone will start following", nil),
        ("valid/other-account", .merge, owner, "This backup is from a different Grimoire account than the one this iPhone follows, so its copies will be added as new copies.", nil),
        ("valid/other-account", .replace, owner, "This backup is from a different Grimoire account than the one this iPhone follows. Replacing makes this iPhone follow the backup's account instead.", " This iPhone will then follow the backup's Grimoire account."),
        ("valid/other-account", .replace, nil, "This iPhone will start following", ""),
        ("valid/minimal", .replace, owner, "This backup doesn't name a Grimoire account. Replacing makes this iPhone stop following the account it follows now.", " This iPhone will then follow no Grimoire account."),
        ("valid/minimal", .merge, owner, nil, nil),
        ("valid/minimal", .replace, nil, nil, ""),
        ("valid/merge-actions", .merge, owner, nil, nil),
    ] as [(String, BackupMode, String?, String?, String?)])
    func thePreviewAndTheConfirmationSayWhatHappensToTheAccount(
        _ file: String, _ mode: BackupMode, _ follows: String?, _ note: String?, _ ending: String?
    ) async throws {
        let setup = try Setup()
        try await setup.follow(follows)
        let shown = try await setup.open(setup.backup(file), in: mode)
        let found = PortabilityStrings.accountNote(shown.plan)
        if let note { #expect(found?.hasPrefix(note) == true, "\(found ?? "none")") } else { #expect(found == nil) }
        guard mode == .replace else { return }
        await setup.model.importBackup(setup.version)
        let message = try #require(setup.model.backupImport?.confirmation).message
        #expect(message.hasSuffix("Safety Backups.\(ending ?? "")"), "\(message)")
    }

    @Test func anIncompletePreviewHasNoAccountNote() async throws {
        let setup = try Setup()
        try await setup.follow(Self.owner)
        let shown = try await setup.open(setup.backup("valid/row-errors"), in: .replace)
        #expect(PortabilityStrings.accountNote(shown.plan) == nil)
    }

    @Test func anotherAccountsMergeAsksFirst() async throws {
        let setup = try Setup()
        try await setup.follow(Self.owner)
        try await setup.open(setup.backup("valid/other-account"))
        await setup.model.importBackup(setup.version)
        let confirmation = try #require(setup.model.backupImport?.confirmation)
        #expect(confirmation.title == "Add Copies From Another Account?")
        #expect(
            confirmation.message
                == "2 copies will be added as new copies, and merging this backup again will add them again.")
        #expect(confirmation.action == "Add 2 Copies")
        #expect(!confirmation.isDestructive)

        setup.model.backupImport?.confirmation = nil         // Cancel
        #expect(setup.model.backupImport?.preview != nil)
        #expect(try await setup.copies().isEmpty)
        #expect(try await setup.events().count == 1)

        await setup.importBackup()
        #expect(try await setup.copies().count == 2)
        #expect(setup.toast == "Backup merged: 2 added, 0 updated.")
    }

    // MARK: Backup imports

    @Test func aMergeAppliesThePreviewAndCloses() async throws {
        let setup = try Setup()
        try await setup.hold("states/merge-before")
        try await setup.open(setup.backup("valid/merge-actions"))
        await setup.model.importBackup(setup.version)
        #expect(setup.model.backupImport == nil)
        #expect(!setup.model.isImporting)
        #expect(setup.toast == "Backup merged: 1 added, 1 updated.")
        #expect(try await setup.copies().count == 6)
        #expect(try await setup.events() == [
            "import_previewed complete=true file_issue=none item_count=5 kind=backup mode=merge",
            "import_done created_count=1 deleted_count=0 kind=backup mode=merge safety_backup=false skipped_count=0 updated_count=1",
        ])
    }

    @Test func aMergeCountsTheCopiesItSkipped() async throws {
        let setup = try Setup()
        try await setup.open(setup.backup("valid/row-errors"))
        await setup.importBackup()
        #expect(setup.toast == "Backup merged: 1 added, 0 updated.")
        #expect(try await setup.events().last
            == "import_done created_count=1 deleted_count=0 kind=backup mode=merge safety_backup=false skipped_count=37 updated_count=0")
    }

    @Test func aMergeWithNothingNewCannotRun() async throws {
        let setup = try Setup()
        try await setup.hold("valid/minimal")
        let shown = try await setup.open(setup.backup("valid/minimal"))
        #expect(shown.isComplete)
        #expect(!shown.canImport)
        await setup.model.importBackup(setup.version)
        #expect(setup.model.backupImport?.preview != nil)
        #expect(try await setup.events().count == 1)
    }

    @Test func aReplaceStartsOnlyFromItsConfirmation() async throws {
        let setup = try Setup()
        try await setup.hold("states/merge-before")
        try await setup.open(setup.backup("valid/merge-actions"), in: .replace)
        await setup.model.importBackup(setup.version)
        let confirmation = try #require(setup.model.backupImport?.confirmation)
        #expect(try await setup.copies().count == 5)
        #expect(confirmation.title == "Replace Your Collection?")
        #expect(confirmation.message.hasPrefix("1 copy not in the backup will be deleted and 3 will be changed to match it. "))
        #expect(confirmation.action == "Replace Collection")
        #expect(confirmation.isDestructive)

        // A yes to a preview that is gone does nothing.
        setup.model.setBackupMode(.merge)
        await setup.model.confirmBackupImport(confirmation)
        try await waitAtLength { setup.model.backupImport?.preview != nil }
        await setup.model.confirmBackupImport(confirmation)
        #expect(setup.model.backupImport?.confirmation == nil)
        #expect(try await setup.copies().count == 5)
        #expect(!FileManager.default.fileExists(atPath: setup.folder.url.appending(path: "Safety Backups").path))

        setup.model.setBackupMode(.replace)
        try await waitAtLength { setup.model.backupImport?.preview != nil }
        await setup.importBackup()
        #expect(setup.model.backupImport == nil)
        #expect(setup.toast == "Collection replaced: 1 added, 3 updated, 1 deleted.")
        #expect(try await setup.events().last
            == "import_done created_count=1 deleted_count=1 kind=backup mode=replace safety_backup=true skipped_count=0 updated_count=3")
        #expect(try FileManager.default.contentsOfDirectory(atPath: setup.folder.url.appending(path: "Safety Backups").path).count == 1)
    }

    @Test(arguments: [BackupMode.merge, .replace])
    func aStaleImportShowsANewPreviewAndWaitsForAnotherTap(_ mode: BackupMode) async throws {
        let setup = try Setup()
        try await setup.hold("states/merge-before")
        try await setup.open(setup.backup("valid/merge-actions"), in: mode)
        let version = setup.version
        try await setup.addCopy()
        await setup.importBackup()
        let shown = try #require(setup.model.backupImport)
        #expect(shown.isStale)
        #expect(shown.version != version)
        #expect(shown.confirmation == nil)
        #expect(shown.preview?.plan.mode == mode)
        #expect(shown.preview?.plan.totals.copiesToDelete == (mode == .replace ? 2 : 0))
        #expect(try await setup.copies().count == 6)
        #expect(setup.toast == nil)
        await setup.model.importBackup(version)              // a tap meant for the old preview
        #expect(try await setup.copies().count == 6)
        #expect(shown.confirmation == nil)
        let token = mode.rawValue
        #expect(try await setup.events().suffix(2) == [
            "import_stale kind=backup mode=\(token)",
            "import_previewed complete=true file_issue=none item_count=5 kind=backup mode=\(token)",
        ])

        await setup.importBackup()
        #expect(setup.model.backupImport == nil)
        #expect(try await setup.copies().count == (mode == .replace ? 5 : 7))
    }

    @Test func aModeChangeTakesTheStaleNoticeAway() async throws {
        let setup = try Setup()
        try await setup.open(setup.backup("valid/minimal"))
        try await setup.addCopy()
        await setup.importBackup()
        #expect(setup.model.backupImport?.isStale == true)
        setup.model.setBackupMode(.replace)
        try await waitAtLength { setup.model.backupImport?.preview != nil }
        #expect(setup.model.backupImport?.isStale == false)
    }

    @Test func aFailedSafetyBackupReplacesNothingAndTryingAgainAsksAgain() async throws {
        let setup = try Setup()
        try await setup.hold("states/merge-before")
        let folder = setup.folder.url.appending(path: "Safety Backups")
        try Data("x".utf8).write(to: folder)                 // a file where the folder goes
        try await setup.open(setup.backup("valid/merge-actions"), in: .replace)
        await setup.importBackup()
        guard case .safetyBackup(let details) = setup.model.backupImport?.failure else {
            Issue.record("\(String(describing: setup.model.backupImport?.failure))")
            return
        }
        #expect(!details.isEmpty)
        #expect(setup.toast == nil)
        #expect(try await setup.copies().count == 5)
        let events = try await setup.events()
        #expect(events.last == "import_failed kind=backup mode=replace stage=safety_backup")
        #expect(!events.joined().contains(setup.folder.url.lastPathComponent))

        try FileManager.default.removeItem(at: folder)
        await setup.model.importBackup(setup.version)        // Try Again
        #expect(setup.model.backupImport?.failure == nil)
        #expect(setup.model.backupImport?.confirmation != nil)
        await setup.importBackup()
        #expect(setup.model.backupImport == nil)
    }

    @Test func aFailedWriteImportsNothingAndTryingAgainImports() async throws {
        let setup = try Setup()
        try await setup.open(setup.backup("valid/minimal"))
        setup.prints.beforeOverlay { throw SteeredCatalog.Failure() }
        await setup.importBackup()
        guard case .write = setup.model.backupImport?.failure else {
            Issue.record("\(String(describing: setup.model.backupImport?.failure))")
            return
        }
        #expect(setup.model.backupImport?.progress.text == nil)
        #expect(try await setup.copies().isEmpty)
        #expect(try await setup.events().last == "import_failed kind=backup mode=merge stage=write")
        setup.prints.beforeOverlay {}
        await setup.importBackup()
        #expect(try await setup.copies().count == 1)
    }

    @Test func aCanceledImportIsNoFailure() async throws {
        let setup = try Setup()
        try await setup.open(setup.backup("valid/minimal"))
        setup.prints.beforeOverlay { throw CancellationError() }
        await setup.importBackup()
        #expect(setup.model.backupImport?.failure == nil)
        #expect(setup.model.backupImport?.preview != nil)
        try await setup.openManaBox(setup.manaBox("collection-export"))
        setup.prints.beforeRead { _ in throw CancellationError() }
        await setup.model.importManaBox(try #require(setup.model.manaBoxImport?.version))
        #expect(setup.model.manaBoxImport?.failure == nil)
        #expect(try await setup.events().count == 2)
    }

    @Test func whileAnImportIsSavedItCannotBeClosedChangedOrStartedAgain() async throws {
        let setup = try Setup()
        let model = setup.model
        try await setup.open(setup.backup("valid/minimal"))
        let version = setup.version
        let gate = Gate()
        setup.prints.beforeRead { if $0 == 1 { await gate.wait() } }
        // Two taps at once.
        let first = Task { await model.importBackup(version) }
        let second = Task { await model.importBackup(version) }
        try await waitAtLength { gate.isWaiting }
        await second.value
        #expect(model.isImporting)
        await model.importBackup(version)
        model.cancelBackupImport()
        model.setBackupMode(.replace)
        model.retryBackupImport()
        model.openManaBox(try setup.manaBox("collection-export"))
        #expect(model.manaBoxImport == nil)
        #expect(model.backupImport?.version == version)
        #expect(model.backupImport?.mode == .merge)
        gate.open()
        await first.value
        #expect(model.backupImport == nil)
        #expect(try await setup.copies().count == 1)
        #expect(try await setup.events().map { $0.prefix { $0 != " " } } == ["import_previewed", "import_done"])
    }

    @Test func aFileOpenedOverAConfirmationTakesItsPlace() async throws {
        let setup = try Setup()
        try await setup.open(setup.backup("valid/minimal"), in: .replace)
        await setup.model.importBackup(setup.version)
        let confirmation = try #require(setup.model.backupImport?.confirmation)
        try await setup.open(setup.backup("valid/other-account"))
        await setup.model.confirmBackupImport(confirmation)
        #expect(setup.model.backupImport?.confirmation == nil)
        #expect(try await setup.copies().isEmpty)
    }

    // MARK: ManaBox

    @Test func aManaBoxFileIsPreviewedAndImported() async throws {
        let setup = try Setup()
        let shown = try await setup.openManaBox(setup.manaBox("collection-export"))
        let totals = shown.preview.totals
        let counts: [Int] = [totals.rowsRead, totals.importableRows, totals.skippedRows, totals.copiesToAdd, totals.groups]
        #expect(counts == [5, 5, 0, 8, 5])
        #expect(shown.rows(.all).first?.title == "Line 2: Lightning Bolt · STA #105 · Foil · Near Mint ×2")
        #expect(shown.canImport)
        await setup.model.importManaBox(setup.version)
        #expect(setup.model.manaBoxImport == nil)
        #expect(setup.toast == "Imported 8 copies.")
        #expect(try await setup.copies().count == 8)
        #expect(try await setup.events() == [
            "import_previewed complete=true file_issue=none item_count=5 kind=manabox_csv mode=add",
            "import_done created_count=8 deleted_count=0 kind=manabox_csv mode=add safety_backup=false skipped_count=0 updated_count=0",
            "copy_added condition=near_mint count=8 finish=foil finish_fell_back=false source=import",
        ])
    }

    @Test func rowsAreFilteredWithTheirIssues() async throws {
        let setup = try Setup()
        let errors = try await setup.openManaBox(setup.manaBox("row-errors"))
        let skipped = errors.rows(.skipped)
        #expect(skipped.count == errors.preview.totals.skippedRows)
        #expect(errors.rows(.all).count == errors.preview.totals.rowsRead)
        #expect(errors.rows(.warnings).isEmpty)
        #expect(skipped[1].title == "Line 3: Lightning Bolt")
        #expect(skipped[1].issues.map(\.text) == ["Line 3: The quantity must be a whole number from 1 to 5000."])
        #expect(skipped[1].issues.first?.isError == true)

        let warned = try await setup.openManaBox(setup.manaBox("flagged-rows"))
        #expect(warned.rows(.skipped).isEmpty)
        #expect(warned.rows(.warnings).count == 2)
        #expect(
            warned.rows(.warnings).first?.issues.map(\.text)
                == ["Line 2: These attributes are not recorded on the copy.\nAttributes: Misprint"])
        #expect(warned.rows(.warnings).first?.issues.first?.isError == false)
    }

    @Test(arguments: [
        ("malformed/dragon-shield", "Missing columns: Name, Collector number, Foil, Scryfall ID"), ("malformed/duplicate-column", "Repeated columns: Quantity"),
    ])
    func aRefusedHeaderNamesItsColumns(_ file: String, _ details: String) async throws {
        let setup = try Setup()
        let shown = try await setup.openManaBox(setup.manaBox(file))
        #expect(
            shown.fileProblem?.message
                == "The file is not a ManaBox export: its header is missing or repeats a required column.\n\(details)")
    }

    /// Nothing in a file can break the list's lines, turn its text around, or fill the screen.
    @Test func textFromTheFileShowsOnItsOwnLine() async throws {
        let setup = try Setup()
        let header = "Name,Set code,Set name,Collector number,Foil,Rarity,Quantity,ManaBox ID,Scryfall ID,Purchase price,Misprint,Altered,Condition,Language,Purchase price currency"
        let name = "A\nB\u{2028}C\u{202E}D\u{2067}E\u{200F}F\tG"
        let long = String(repeating: "x", count: 300)
        let file = setup.folder.url.appending(path: "a.csv")
        try Data("""
            \(header)
            "\(name)",,,,normal,,0,,,,,,near_mint,en,
            Lightning Bolt,STA,,105,foil,,1,,,,,,near_mint,"d\ne\u{202E}\(long)",
            """.utf8).write(to: file)
        let shown = try await setup.openManaBox(file)
        #expect(shown.rows(.skipped).first?.title == "Line 2: A B C D E F G")
        let warning = try #require(shown.rows(.warnings).first?.issues.last?.text)
        let end = try #require(warning.split(separator: "\n").last)
        #expect(warning.split(separator: "\n").count == 2)
        #expect(end == "Language: d e \(long.prefix(251))")
    }

    /// The first row is skipped, so `copy_added` names the first one that was imported.
    @Test func copyAddedNamesTheFirstImportableRow() async throws {
        let setup = try Setup()
        try await setup.openManaBox(setup.manaBox("row-errors"))
        await setup.model.importManaBox(setup.version)
        let events = try await setup.events()
        #expect(events.dropFirst().first?.contains("skipped_count=8") == true, "\(events)")
        #expect(events.last == "copy_added condition=near_mint count=1 finish=nonfoil finish_fell_back=false source=import")
    }

    @Test(arguments: [
        ("too-many-copies", "import_too_large", 7), ("all-rows-skipped", "no_importable_rows", nil),
        ("invalid-utf8", "invalid_encoding", 0),
    ] as [(String, String, Int?)])
    func aRefusedManaBoxFileCannotBeImported(_ file: String, _ code: String, _ rows: Int?) async throws {
        let setup = try Setup()
        let shown = try await setup.openManaBox(setup.manaBox(file))
        #expect(!shown.canImport)
        #expect(shown.fileIssue?.code == code)
        if let rows { #expect(shown.itemCount == rows) }
        await setup.model.importManaBox(setup.version)
        #expect(try await setup.copies().isEmpty)
        setup.model.cancelManaBoxImport()
        #expect(try await setup.events() == [
            "import_previewed complete=false file_issue=\(code) item_count=\(shown.itemCount) kind=manabox_csv mode=add",
            "import_cancelled complete=false kind=manabox_csv mode=add",
        ])
    }

    @Test func aManaBoxFilesIssueNeverReadsAsNone() {
        #expect(ManaBoxImportPreview.token(complete: true, code: nil) == .noIssue)
        for issue in ManaBoxFileIssue.allCases {
            #expect(ManaBoxImportPreview.token(complete: false, code: issue.rawValue) == ImportPreviewed.FileIssue(issue))
        }
        #expect(ManaBoxImportPreview.token(complete: false, code: "catalog_not_synced") == nil)
        #expect(ManaBoxImportPreview.token(complete: false, code: nil) == nil)
    }

    @Test func aStaleManaBoxImportAddsNothing() async throws {
        let setup = try Setup()
        let shown = try await setup.openManaBox(setup.manaBox("collection-export"))
        let version = setup.version
        setup.prints.hide([try #require(shown.preview.rows.first?.print?.id)])
        await setup.model.importManaBox(version)
        #expect(setup.model.manaBoxImport?.isStale == true)
        #expect(setup.model.manaBoxImport?.version != version)
        await setup.model.importManaBox(version)             // a tap meant for the old preview
        #expect(setup.model.manaBoxImport?.isStale == true)
        #expect(try await setup.copies().isEmpty)
        #expect(try await setup.events().suffix(2) == [
            "import_stale kind=manabox_csv mode=add",
            "import_previewed complete=true file_issue=none item_count=5 kind=manabox_csv mode=add",
        ])
        await setup.model.importManaBox(setup.version)
        #expect(setup.model.manaBoxImport == nil)
    }

    @Test func aFailedManaBoxWriteCanBeTriedAgain() async throws {
        let setup = try Setup()
        try await setup.openManaBox(setup.manaBox("collection-export"))
        setup.prints.beforeRead { _ in throw SteeredCatalog.Failure() }
        await setup.model.importManaBox(setup.version)
        #expect(setup.model.manaBoxImport?.failure != nil)
        #expect(try await setup.events().last == "import_failed kind=manabox_csv mode=add stage=write")
        setup.prints.beforeRead { _ in }
        await setup.model.importManaBox(setup.version)
        #expect(try await setup.copies().count == 8)
    }

    /// A backup opened from outside waits for a ManaBox import, and for its result to be closed.
    @Test(arguments: ["success", "failure", "stale"])
    func aBackupOpenedDuringAManaBoxImportWaits(_ result: String) async throws {
        let setup = try Setup()
        let model = setup.model
        let shown = try await setup.openManaBox(setup.manaBox("collection-export"))
        let version = setup.version, backup = try setup.backup("valid/minimal")
        let gate = Gate()
        setup.prints.beforeRead { count in
            guard count == 1 else { return }
            await gate.wait()
            if result == "failure" { throw SteeredCatalog.Failure() }
        }
        if result == "stale" { setup.prints.hide([try #require(shown.preview.rows.first?.print?.id)]) }
        let first = Task { await model.importManaBox(version) }
        try await waitAtLength { gate.isWaiting }
        #expect(model.manaBoxImport?.progress.text == "Saving 8 copies…")
        await model.importManaBox(version)                   // a second tap
        model.cancelManaBoxImport()
        #expect(model.manaBoxImport?.version == version)
        model.openFile(backup)
        #expect(model.backupImport == nil)
        gate.open()
        await first.value
        if result != "success" {
            #expect(model.manaBoxImport != nil)
            #expect(model.backupImport == nil)
            model.cancelManaBoxImport()
            #expect(model.backupImport == nil)               // the sheet is still leaving
            model.manaBoxImportClosed()
        }
        try await waitAtLength { model.backupImport?.preview != nil }
        #expect(model.backupImport?.url == backup)
        if result == "success" { #expect(setup.toast == "Imported 8 copies.") }
    }

    /// The other way around: a backup imported over an open ManaBox preview, which has nothing to
    /// say about it.
    @Test func aBackupThatWaitedShowsAfterASuccessOverAManaBoxPreview() async throws {
        let setup = try Setup()
        let model = setup.model
        try await setup.openManaBox(setup.manaBox("collection-export"))
        try await setup.open(setup.backup("valid/minimal"))
        let version = try #require(model.backupImport?.version), next = try setup.backup("valid/other-account")
        let gate = Gate()
        setup.prints.beforeRead { if $0 == 1 { await gate.wait() } }
        let first = Task { await model.importBackup(version) }
        try await waitAtLength { gate.isWaiting }
        model.openFile(next)
        #expect(model.backupImport?.version == version)
        gate.open()
        await first.value
        #expect(model.backupImport?.url == next)
        #expect(model.manaBoxImport?.preview != nil)
    }

    // MARK: Stores that did not open

    @Test func withoutACatalogOnlyTheExportWorks() async throws {
        let setup = try Setup(catalogOpens: false)
        #expect(setup.model.importUnavailable == SettingsView.catalogProblem)
        #expect(setup.model.portability != nil)
        #expect(await setup.model.exportBackup())
        setup.model.openManaBox(try setup.manaBox("collection-export"))
        guard case .unavailable(let sentence) = setup.model.manaBoxImport?.stage else {
            Issue.record("The file was read")
            return
        }
        #expect(sentence == SettingsView.catalogProblem)
    }

    @Test func withoutACollectionNothingWorks() async throws {
        let setup = try Setup(collectionOpens: false)
        #expect(setup.model.importUnavailable == AppTab.collectionUnavailable)
        #expect(setup.model.portability == nil)
        #expect(await setup.model.exportBackup() == false)
        #expect(setup.model.exportFailure == nil)
    }

    // MARK: Progress

    @Test func aStatusLineNeverGoesBackOrOutlivesItsTask() async throws {
        let setup = try Setup()
        try await setup.hold("valid/finishes-and-conditions")
        // The service's own reports, since the package alone can make one.
        let reports = Mutex<[PortabilityProgress]>([])
        _ = try await #require(setup.model.portability).exportBackup { report in reports.withLock { $0.append(report) } }
        let report = try #require(reports.withLock { $0.first })
        #expect(PortabilityStrings.status(report) == "Writing 0 of \(PortabilityStrings.copies(report.total))")

        let progress = ProgressStatus()
        let first = progress.start("Saving")
        #expect(progress.text == "Saving")
        first(report)
        try await waitAtLength { progress.text != "Saving" }
        progress.end()
        first(report)
        try await Task.sleep(for: .milliseconds(100))
        #expect(progress.text == nil)
    }

    /// While the plan is rebuilt and the safety backup is written, before the first copy is.
    @Test(arguments: [
        ("valid/merge-actions", BackupMode.merge, "Saving 0 of 2 copies"), ("valid/merge-actions", .replace, "Saving 0 of 5 copies"),
        ("states/merge-before", .replace, "Saving…"),        // nothing to write but the safety backup
    ])
    func savingABackupSaysSoFromTheStart(_ file: String, _ mode: BackupMode, _ text: String) async throws {
        let setup = try Setup()
        try await setup.hold("states/merge-before")
        try await setup.open(setup.backup(file), in: mode)
        let gate = Gate(), model = setup.model
        setup.prints.beforeRead { if $0 == 1 { await gate.wait() } }
        let saving = Task { await setup.importBackup() }
        try await waitAtLength { gate.isWaiting }
        #expect(model.isImporting)
        #expect(model.backupImport?.progress.text == text)
        gate.open()
        await saving.value
        #expect(model.backupImport == nil)
    }

    @Test func readingABackupReportsItsProgress() async throws {
        let setup = try Setup()
        let gate = Gate()
        setup.prints.beforeRead { _ in await gate.wait() }
        setup.model.openBackup(try setup.backup("valid/merge-actions"))
        try await waitAtLength { setup.model.backupImport?.progress.text != nil }
        #expect(setup.model.backupImport?.progress.text == "Reading 0 of 5 copies")
        gate.open()
        try await waitAtLength { setup.model.backupImport?.preview != nil }
        #expect(setup.model.backupImport?.progress.text == nil)
    }

    /// Its service reports no progress, so no count is shown that would never move.
    @Test func aManaBoxFileSaysThatItIsBeingReadWithoutACount() async throws {
        let setup = try Setup()
        let gate = Gate()
        setup.prints.beforeRead { _ in await gate.wait() }
        setup.model.openManaBox(try setup.manaBox("collection-export"))
        #expect(setup.model.manaBoxImport?.progress.text == "Reading the file…")
        try await waitAtLength { gate.isWaiting }
        #expect(setup.model.manaBoxImport?.progress.text == "Reading the file…")
        gate.open()
        try await waitAtLength { setup.model.manaBoxImport?.preview != nil }
        #expect(setup.model.manaBoxImport?.progress.text == nil)
    }

    // MARK: The source

    @Test func everyEventGoesThroughTheAppModel() throws {
        let folder = URL(filePath: #filePath).deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
            .appending(path: "Grimoire/Portability")
        let files = try FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil)
        #expect(files.contains { $0.lastPathComponent == "PortabilityModel.swift" })
        for file in files {
            let source = try String(contentsOf: file, encoding: .utf8)
            #expect(!source.contains("EventLog.record") && !source.contains("eventLog.record"), "\(file.lastPathComponent)")
        }
    }
}
