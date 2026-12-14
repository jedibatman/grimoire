// The app model (design, Decision 12 and Interfaces, "App Model"): each store opens or fails
// on its own, launch() reconciles and records catalog_updated but never app_opened, a cold
// start records exactly one app_opened, and backgrounding writes what was recorded. The
// fixture catalog is the bundled catalog.sqlite read through a copy of its manifest whose
// catalog_sha256 the test chooses, so a test can make the catalog look changed or not.
import Foundation
import GRDB
import GrimoireData
import GrimoireEvents
import Synchronization
import SwiftUI
import Testing
import UIKit

@testable import Grimoire

/// A folder under the temporary directory, removed when released.
final class ScratchFolder {
    let url: URL

    init() throws {
        url = FileManager.default.temporaryDirectory.appending(path: "grimoire-app-tests-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
    }

    deinit {
        try? FileManager.default.removeItem(at: url)
    }

    /// Every file's bytes but SQLite's `-shm` shared-memory index, which holds no data.
    func snapshot() throws -> [String: Data] {
        var files: [String: Data] = [:]
        for name in try FileManager.default.contentsOfDirectory(atPath: url.path) where !name.hasSuffix("-shm") {
            files[name] = try Data(contentsOf: url.appending(path: name))
        }
        return files
    }
}

/// A clock the test moves by hand, for the usage log's sessions.
final class ManualClock: Sendable {
    private let date = Mutex(Date(timeIntervalSince1970: 1_796_724_900))   // 2026-12-08T10:15:00Z

    var now: @Sendable () -> Date { { [self] in date.withLock { $0 } } }

    func advance(minutes: Double) {
        date.withLock { $0 = $0.addingTimeInterval(minutes * 60) }
    }
}

enum Fixture {
    struct Failure: Error {}

    static let recordedHash = String(repeating: "1", count: 64)
    static let changedHash = String(repeating: "2", count: 64)

    /// The bundled catalog, opened through a manifest copy in `folder` with `catalogSHA256`.
    static func catalog(in folder: ScratchFolder, catalogSHA256: String) throws -> CatalogStore {
        let database = try #require(Bundle.main.url(forResource: "catalog", withExtension: "sqlite"))
        let manifest = try #require(Bundle.main.url(forResource: "catalog-manifest", withExtension: "json"))
        var json = try #require(try JSONSerialization.jsonObject(with: Data(contentsOf: manifest)) as? [String: Any])
        json["catalog_sha256"] = catalogSHA256
        let copy = folder.url.appending(path: "catalog-manifest-\(catalogSHA256.prefix(8)).json")
        try JSONSerialization.data(withJSONObject: json, options: [.sortedKeys]).write(to: copy)
        return try CatalogStore(databaseURL: database, manifestURL: copy)
    }

    static func eventLog(clock: ManualClock = ManualClock()) throws -> EventLog {
        try .inMemory(appVersion: "0.1.0 (1)", now: clock.now)
    }

    /// Every stored event, oldest first, after the pending ones are written.
    static func events(_ log: EventLog) async throws -> [StoredEvent] {
        await log.flush()
        return try await log.events(limit: 1_000).reversed()
    }

    static func payload(_ event: StoredEvent) throws -> [String: Any] {
        try #require(try JSONSerialization.jsonObject(with: Data(event.payload.utf8)) as? [String: Any])
    }

    static func copies(_ database: UserDatabase) async throws -> [Copy] {
        try await database.writer.read { db in try Copy.order(Column("id")).fetchAll(db) }
    }

    static func copy(printID: UUID?) -> Copy {
        let date = Date(timeIntervalSince1970: 1_796_724_900)
        return Copy(
            id: UUID(), name: "Fixture Copy", setCode: "LEA", collectorNumber: "1", catalogPrintID: printID,
            finish: .nonfoil, notes: nil, insertedAt: date, updatedAt: date)
    }
}

/// Waits, without blocking the main actor, until `condition` holds or 5 seconds pass.
@MainActor
func waitUntil(_ condition: () -> Bool) async throws {
    let deadline = ContinuousClock.now + .seconds(5)
    while !condition() {
        guard ContinuousClock.now < deadline else {
            Issue.record("Timed out waiting for the condition")
            return
        }
        try await Task.sleep(for: .milliseconds(10))
    }
}

@MainActor
struct AppModelTests {
    // MARK: Launch and the catalog

    @Test func launchOpensTheCatalogAndReportsReady() async throws {
        let folder = try ScratchFolder()
        let model = AppModel(
            catalog: { try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash) },
            userDatabase: { try .inMemory() }, eventLog: { try Fixture.eventLog() })
        await model.launch()
        guard case .ready(let manifest) = model.catalogState else {
            Issue.record("The catalog is \(model.catalogState)")
            return
        }
        #expect(manifest.catalogSHA256 == Fixture.changedHash)
        #expect(model.catalog != nil)
        #expect(model.collectionState == .ready)
        #expect(model.userDatabase != nil)
        #expect(model.usageLogAvailable)
        #expect(model.eventLog != nil)
        #expect(!model.uiTesting)
    }

    @Test func catalogThatFailsToOpenIsUnavailableAndRecordsNoCatalogUpdate() async throws {
        let log = try Fixture.eventLog()
        let model = AppModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { log })
        await model.launch()
        #expect(model.catalogState == .unavailable)
        #expect(model.catalog == nil)
        #expect(model.collectionState == .ready)
        #expect(try await Fixture.events(log).isEmpty)
    }

    @Test func firstLaunchRecordsCatalogUpdatedAsFirstInstall() async throws {
        let folder = try ScratchFolder()
        let log = try Fixture.eventLog()
        let catalog = try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash)
        let model = AppModel(catalog: { catalog }, userDatabase: { try .inMemory() }, eventLog: { log })
        await model.launch()
        let events = try await Fixture.events(log)
        #expect(events.map(\.name) == ["catalog_updated"])
        let payload = try Fixture.payload(try #require(events.first))
        #expect(payload["first_install"] as? Bool == true)
        #expect(payload["unresolved_copies"] as? Int == 0)
        #expect(payload["print_count"] as? Int == catalog.manifest.counts.prints)
    }

    @Test func launchAfterACatalogChangeCountsUnresolvedCopiesAndChangesNone() async throws {
        let folder = try ScratchFolder()
        let log = try Fixture.eventLog()
        let earlier = try Fixture.catalog(in: folder, catalogSHA256: Fixture.recordedHash)
        let catalog = try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash)
        let hit = try #require(try await catalog.searchNames(prefix: "lightning", limit: 1).first)
        let known = try #require(try await catalog.catalogPrints(oracleID: hit.oracleID).first)

        let database = try UserDatabase.inMemory()
        _ = try await database.reconcile(with: earlier)
        try await database.writer.write { db in
            try Fixture.copy(printID: known.id).insert(db)
            try Fixture.copy(printID: UUID()).insert(db)        // a print this catalog never held
            try Fixture.copy(printID: nil).insert(db)
        }
        let before = try await Fixture.copies(database)

        let model = AppModel(catalog: { catalog }, userDatabase: { database }, eventLog: { log })
        await model.launch()

        let events = try await Fixture.events(log)
        #expect(events.map(\.name) == ["catalog_updated"])
        let payload = try Fixture.payload(try #require(events.first))
        #expect(payload["first_install"] as? Bool == false)
        #expect(payload["unresolved_copies"] as? Int == 1)
        #expect(try await Fixture.copies(database) == before)
    }

    @Test func launchWithAnUnchangedCatalogRecordsNothing() async throws {
        let folder = try ScratchFolder()
        let log = try Fixture.eventLog()
        let catalog = try Fixture.catalog(in: folder, catalogSHA256: Fixture.recordedHash)
        let database = try UserDatabase.inMemory()
        _ = try await database.reconcile(with: catalog)
        let model = AppModel(catalog: { catalog }, userDatabase: { database }, eventLog: { log })
        await model.launch()
        #expect(try await Fixture.events(log).isEmpty)
    }

    @Test func launchRunsOncePerProcess() async throws {
        let folder = try ScratchFolder()
        let log = try Fixture.eventLog()
        let model = AppModel(
            catalog: { try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash) },
            userDatabase: { try .inMemory() }, eventLog: { log })
        await model.launch()
        await model.launch()
        #expect(try await Fixture.events(log).map(\.name) == ["catalog_updated"])
    }

    // MARK: The usage log revision

    @Test func usageLogRevisionRisesAfterRecordAndAfterLaunch() async throws {
        let model = AppModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { try Fixture.eventLog() })
        let start = model.usageLogRevision
        model.record(TabSelected(tab: .search))
        #expect(model.usageLogRevision > start)
        let afterRecord = model.usageLogRevision
        await model.launch()                               // records nothing: the catalog is unavailable
        #expect(model.usageLogRevision > afterRecord)
    }

    @Test func recordWritesThroughTheEventLog() async throws {
        let log = try Fixture.eventLog()
        let model = AppModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { log })
        model.record(TabSelected(tab: .search))
        let events = try await Fixture.events(log)
        #expect(events.map(\.name) == ["tab_selected"])
        #expect(try Fixture.payload(try #require(events.first))["tab"] as? String == "search")
    }

    // MARK: A store that fails on its own

    @Test func newerUserDatabaseIsRefusedAndLeftUnchanged() async throws {
        let folder = try ScratchFolder()
        let url = folder.url.appending(path: "user.sqlite")
        do {
            let database = try UserDatabase(url: url)
            try await database.writer.write { db in
                try Fixture.copy(printID: UUID()).insert(db)
                try db.execute(sql: "INSERT INTO grdb_migrations (identifier) VALUES ('9999_future_change')")
            }
            try database.writer.close()
        }
        let before = try folder.snapshot()
        let log = try Fixture.eventLog()
        let catalogFolder = try ScratchFolder()

        let model = AppModel(
            catalog: { try Fixture.catalog(in: catalogFolder, catalogSHA256: Fixture.changedHash) },
            userDatabase: { try UserDatabase(url: url) }, eventLog: { log })
        await model.launch()

        #expect(model.collectionState == .unavailable(.newerSchema))
        #expect(model.userDatabase == nil)
        #expect(AppTab.collection.message(in: model) ==
            "Your collection could not be opened. Nothing in it was changed. Install the newest Grimoire build from Xcode.")
        #expect(AppTab.search.message(in: model) == "Catalog search is not built yet.")
        #expect(try await Fixture.events(log).isEmpty)       // reconcile did not run: no catalog_updated
        #expect(try folder.snapshot() == before)
        #expect(UsageLogSection.notice(for: model) == nil)
        try hostSettings(model)                              // Settings still opens
    }

    @Test func readyCollectionShowsThePlaceholder() throws {
        let model = AppModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { try Fixture.eventLog() })
        #expect(AppTab.collection.message(in: model) == "The collection is not built yet.")
        #expect(AppTab.settings.message(in: model) == nil)
    }

    @Test func eventLogThatFailsToOpenLeavesTheAppWorking() async throws {
        let folder = try ScratchFolder()
        let model = AppModel(
            catalog: { try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash) },
            userDatabase: { try .inMemory() }, eventLog: { throw Fixture.Failure() })
        #expect(!model.usageLogAvailable)
        #expect(model.eventLog == nil)
        #expect(UsageLogSection.notice(for: model) == "The usage log could not be opened. Grimoire keeps working without it.")
        model.record(TabSelected(tab: .search))            // dropped, never thrown
        model.sceneBecameActive()
        await model.sceneEnteredBackground()
        await model.launch()
        #expect(model.collectionState == .ready)
        try hostSettings(model)
    }

    @Test func availableEventLogShowsNoNotice() throws {
        let model = AppModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { try Fixture.eventLog() })
        #expect(UsageLogSection.notice(for: model) == nil)
    }

    // MARK: app_opened

    @Test func launchRecordsNoAppOpened() async throws {
        let folder = try ScratchFolder()
        let log = try Fixture.eventLog()
        let model = AppModel(
            catalog: { try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash) },
            userDatabase: { try .inMemory() }, eventLog: { log })
        await model.launch()
        #expect(try await !Fixture.events(log).map(\.name).contains("app_opened"))
    }

    @Test(arguments: [true, false])
    func coldStartRecordsExactlyOneAppOpened(launchFirst: Bool) async throws {
        let folder = try ScratchFolder()
        let log = try Fixture.eventLog()
        let model = AppModel(
            catalog: { try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash) },
            userDatabase: { try .inMemory() }, eventLog: { log })
        if launchFirst {
            await model.launch()
            model.sceneBecameActive()
        } else {
            model.sceneBecameActive()                        // the first activation, before launch() has finished
            await model.launch()
        }
        try await waitUntil { model.usageLogRevision >= 3 }  // record, record, and launch() finishing
        try await Task.sleep(for: .milliseconds(200))        // time for an extra record to show up
        #expect(model.usageLogRevision == 3)
        let events = try await Fixture.events(log)
        #expect(events.map(\.name).sorted() == ["app_opened", "catalog_updated"])
        let payload = try Fixture.payload(try #require(events.first { $0.name == "app_opened" }))
        #expect(payload["cold_start"] as? Bool == true)
        #expect(payload["new_session"] as? Bool == true)
    }

    @Test(arguments: [(10.0, false), (31.0, true)])
    func returningRecordsAWarmAppOpened(minutesAway: Double, newSession: Bool) async throws {
        let clock = ManualClock()
        let log = try Fixture.eventLog(clock: clock)
        let model = AppModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { log })
        await model.launch()
        model.sceneBecameActive()
        try await waitUntil { model.usageLogRevision >= 2 }
        let firstSession = await log.sessionID

        model.scenePhaseChanged(to: .background)
        await model.backgroundWork?.value
        clock.advance(minutes: minutesAway)
        model.sceneBecameActive()
        try await waitUntil { model.usageLogRevision >= 3 }

        let opened = try await Fixture.events(log).filter { $0.name == "app_opened" }
        #expect(opened.count == 2)
        let payload = try Fixture.payload(try #require(opened.last))
        #expect(payload["cold_start"] as? Bool == false)
        #expect(payload["new_session"] as? Bool == newSession)
        #expect((await log.sessionID != firstSession) == newSession)
    }

    @Test func activationWithoutABackgroundRecordsNothing() async throws {
        let log = try Fixture.eventLog()
        let model = AppModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { log })
        model.sceneBecameActive()                            // the cold start
        model.sceneBecameActive()                            // inactive to active: Control Center, a system alert
        try await waitUntil { model.usageLogRevision >= 1 }
        try await Task.sleep(for: .milliseconds(200))
        #expect(model.usageLogRevision == 1)
        #expect(try await Fixture.events(log).filter { $0.name == "app_opened" }.count == 1)

        model.scenePhaseChanged(to: .background)
        await model.backgroundWork?.value
        model.sceneBecameActive()                            // back from the background
        model.sceneBecameActive()
        try await waitUntil { model.usageLogRevision >= 2 }
        try await Task.sleep(for: .milliseconds(200))
        #expect(model.usageLogRevision == 2)
        let opened = try await Fixture.events(log).filter { $0.name == "app_opened" }
        #expect(opened.count == 2)
        #expect(try Fixture.payload(try #require(opened.last))["cold_start"] as? Bool == false)
    }

    @Test func aBackgroundAndAnActivationInOneTurnRecordAnAppOpened() async throws {
        // The scene phase handler starts sceneEnteredBackground() in a Task; an activation that
        // arrives before that Task runs must still see the background.
        let log = try Fixture.eventLog()
        let model = AppModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { log })
        model.scenePhaseChanged(to: .active)                 // the cold start
        try await waitUntil { model.usageLogRevision >= 1 }
        model.scenePhaseChanged(to: .background)
        model.scenePhaseChanged(to: .active)                 // in the same main-actor turn
        try await waitUntil { model.usageLogRevision >= 2 }
        let opened = try await Fixture.events(log).filter { $0.name == "app_opened" }
        #expect(opened.count == 2)
        #expect(try Fixture.payload(try #require(opened.last))["cold_start"] as? Bool == false)
    }

    @Test func aBackgroundTaskThatRunsAfterTheActivationLeavesNoBackgroundBehind() async throws {
        // Background and active in one turn: the background Task runs after the activation, and
        // must not mark a background again, or a later inactive-to-active return (Control
        // Center) records a third app_opened.
        let log = try Fixture.eventLog()
        let model = AppModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { log })
        model.scenePhaseChanged(to: .active)                 // the cold start
        try await waitUntil { model.usageLogRevision >= 1 }
        model.scenePhaseChanged(to: .background)
        model.scenePhaseChanged(to: .active)
        await model.backgroundWork?.value
        try await waitUntil { model.usageLogRevision >= 2 }
        model.scenePhaseChanged(to: .active)                 // inactive to active: Control Center
        try await Task.sleep(for: .milliseconds(200))
        #expect(model.usageLogRevision == 2)
        #expect(try await Fixture.events(log).filter { $0.name == "app_opened" }.count == 2)
    }

    @Test func theExportDirectoryDefaultsToTheTemporaryDirectory() {
        let model = AppModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { try Fixture.eventLog() })
        #expect(model.exportDirectory == FileManager.default.temporaryDirectory)
    }

    @Test func enteringTheBackgroundWritesWhatWasRecorded() async throws {
        let log = try Fixture.eventLog()
        let model = AppModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { log })
        // Enough events that the drain task is still writing when the loop ends, so the count
        // below is short unless sceneEnteredBackground() waited for it.
        let recorded = 5_000
        for index in 0..<recorded {
            model.record(TabSelected(tab: TabSelected.Tab.allCases[index % 4]))
        }
        await model.sceneEnteredBackground()
        #expect(try await log.count() == recorded)         // no flush() here: sceneEnteredBackground() awaited it
    }

    /// Hosts Settings in a window and lays it out. This can fail only by trapping: a unit test
    /// gets no accessibility tree from a hosted SwiftUI view, so it cannot read the text shown.
    /// What Settings says in each state is checked through `UsageLogSection.notice(for:)` and
    /// `AppTab.message(in:)`, and the normal state on screen by ShellTests.
    private func hostSettings(_ model: AppModel) throws {
        let scene = try #require(UIApplication.shared.connectedScenes.first as? UIWindowScene)
        let controller = UIHostingController(rootView: NavigationStack { SettingsView() }.environment(model))
        let window = UIWindow(windowScene: scene)
        window.rootViewController = controller
        window.makeKeyAndVisible()
        defer { window.isHidden = true }
        controller.view.layoutIfNeeded()
    }
}

struct SettingsCatalogRowsTests {
    @Test @MainActor func catalogRowsComeFromTheManifest() throws {
        let folder = try ScratchFolder()
        let manifest = try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash).manifest
        let rows = SettingsView.catalogRows(manifest)
        #expect(rows.map(\.label) == ["Card Data From", "Prices From", "Cards", "Printings", "Sets"])
        let date = try #require(ISO8601DateFormatter().date(from: manifest.seed.sourceUpdatedAt))
        var style = Date.FormatStyle(date: .abbreviated, time: .omitted)
        style.timeZone = try #require(TimeZone(identifier: "UTC"))
        #expect(rows[0].value == date.formatted(style))
        #expect(rows[1].value == rows[0].value)
        #expect(rows[2].value == manifest.counts.oracleCards.formatted())
        #expect(rows[3].value == manifest.counts.prints.formatted())
        #expect(rows[4].value == manifest.counts.sets.formatted())
        #expect(rows[3].value.count > String(manifest.counts.prints).count)   // grouping separators
    }
}
