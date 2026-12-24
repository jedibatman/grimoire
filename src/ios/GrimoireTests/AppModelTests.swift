// The app model (design, Decision 12 and Interfaces, "App Model"): each store opens or fails
// on its own, launch() reconciles and records catalog_updated but never app_opened, a cold
// start records exactly one app_opened, and backgrounding writes what was recorded. The
// fixture catalog is the bundled catalog.sqlite read through a copy of its manifest whose
// catalog_sha256 the test chooses, so a test can make the catalog look changed or not.
import CryptoKit
import Foundation
import GRDB
import GrimoireCollection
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
        let model = try Fixture.appModel(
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
        let model = try Fixture.appModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { log })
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
        let model = try Fixture.appModel(catalog: { catalog }, userDatabase: { try .inMemory() }, eventLog: { log })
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

        let model = try Fixture.appModel(catalog: { catalog }, userDatabase: { database }, eventLog: { log })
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
        let model = try Fixture.appModel(catalog: { catalog }, userDatabase: { database }, eventLog: { log })
        await model.launch()
        #expect(try await Fixture.events(log).isEmpty)
    }

    @Test func launchRunsOncePerProcess() async throws {
        let folder = try ScratchFolder()
        let log = try Fixture.eventLog()
        let model = try Fixture.appModel(
            catalog: { try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash) },
            userDatabase: { try .inMemory() }, eventLog: { log })
        await model.launch()
        await model.launch()
        #expect(try await Fixture.events(log).map(\.name) == ["catalog_updated"])
    }

    // MARK: The usage log revision

    @Test func usageLogRevisionRisesAfterRecordAndAfterLaunch() async throws {
        let model = try Fixture.appModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { try Fixture.eventLog() })
        let start = model.usageLogRevision
        model.record(TabSelected(tab: .search))
        #expect(model.usageLogRevision > start)
        let afterRecord = model.usageLogRevision
        await model.launch()                               // records nothing: the catalog is unavailable
        #expect(model.usageLogRevision > afterRecord)
    }

    @Test func recordWritesThroughTheEventLog() async throws {
        let log = try Fixture.eventLog()
        let model = try Fixture.appModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { log })
        model.record(TabSelected(tab: .search))
        let events = try await Fixture.events(log)
        #expect(events.map(\.name) == ["tab_selected"])
        #expect(try Fixture.payload(try #require(events.first))["tab"] as? String == "search")
    }

    // MARK: A store that fails on its own

    @Test(.keyWindow) func newerUserDatabaseIsRefusedAndLeftUnchanged() async throws {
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

        let model = try Fixture.appModel(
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
        let model = try Fixture.appModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { try Fixture.eventLog() })
        #expect(AppTab.collection.message(in: model) == "The collection is not built yet.")
        #expect(AppTab.settings.message(in: model) == nil)
    }

    @Test(.keyWindow) func eventLogThatFailsToOpenLeavesTheAppWorking() async throws {
        let folder = try ScratchFolder()
        let model = try Fixture.appModel(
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
        let model = try Fixture.appModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { try Fixture.eventLog() })
        #expect(UsageLogSection.notice(for: model) == nil)
    }

    // MARK: app_opened

    @Test func launchRecordsNoAppOpened() async throws {
        let folder = try ScratchFolder()
        let log = try Fixture.eventLog()
        let model = try Fixture.appModel(
            catalog: { try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash) },
            userDatabase: { try .inMemory() }, eventLog: { log })
        await model.launch()
        #expect(try await !Fixture.events(log).map(\.name).contains("app_opened"))
    }

    @Test(arguments: [true, false])
    func coldStartRecordsExactlyOneAppOpened(launchFirst: Bool) async throws {
        let folder = try ScratchFolder()
        let log = try Fixture.eventLog()
        let model = try Fixture.appModel(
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
        let model = try Fixture.appModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { log })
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
        let model = try Fixture.appModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { log })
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
        let model = try Fixture.appModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { log })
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
        let model = try Fixture.appModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { log })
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

    @Test func theExportDirectoryDefaultsToTheTemporaryDirectory() throws {
        let model = try Fixture.appModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { try Fixture.eventLog() })
        #expect(model.exportDirectory == FileManager.default.temporaryDirectory)
    }

    @Test func enteringTheBackgroundWritesWhatWasRecorded() async throws {
        let log = try Fixture.eventLog()
        let model = try Fixture.appModel(catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { log })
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

// MARK: - This change's members (change add-ios-catalog-and-collection, Decision 19)

/// A Scryfall transport that answers in memory and records each request. `.notFound` answers a
/// `/cards/collection` request naming every id not found and an image request with a PNG
/// signature; `.hold` keeps each request until its task is cancelled; `.unexpected`, the
/// fixtures' default, fails the test and throws for any request.
final class StubTransport: ScryfallTransport {
    enum Mode { case notFound, hold, unexpected }

    private let mode: Mode
    private let sent = Mutex<[URLRequest]>([])

    init(_ mode: Mode = .notFound) { self.mode = mode }

    var requests: [URLRequest] { sent.withLock { $0 } }

    static let png = Data([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00])

    func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        sent.withLock { $0.append(request) }
        if mode == .unexpected {
            Issue.record("Unexpected request: \(request.httpMethod ?? "GET") \(request.url?.absoluteString ?? "")")
            throw URLError(.notConnectedToInternet)
        }
        if mode == .hold {
            try await Task.sleep(for: .seconds(600))
        }
        guard let url = request.url,
              let response = HTTPURLResponse(url: url, statusCode: 200, httpVersion: nil, headerFields: nil)
        else { throw URLError(.badURL) }
        guard request.httpMethod == "POST" else { return (Self.png, response) }
        guard let body = try JSONSerialization.jsonObject(with: request.httpBody ?? Data()) as? [String: Any],
              let identifiers = body["identifiers"] as? [[String: String]]
        else { throw URLError(.cannotParseResponse) }
        let answer: [String: Any] = ["object": "list", "not_found": identifiers, "data": [Any]()]
        return (try JSONSerialization.data(withJSONObject: answer), response)
    }
}

/// An available network whose `isAvailable` answers only once the test opens the gate.
final class GatedNetworkStatus: NetworkStatus {
    private struct State {
        var open = false
        var waiters: [CheckedContinuation<Void, Never>] = []
    }

    private let state = Mutex(State())

    /// The reads waiting at the gate.
    var waiting: Int { state.withLock { $0.waiters.count } }

    var isAvailable: Bool {
        get async {
            await withCheckedContinuation { continuation in
                let pass = state.withLock { state -> Bool in
                    if state.open { return true }
                    state.waiters.append(continuation)
                    return false
                }
                if pass { continuation.resume() }
            }
            return true
        }
    }

    var isConstrained: Bool { false }
    func changes() -> AsyncStream<Void> { AsyncStream { $0.finish() } }

    func open() {
        let waiters = state.withLock { state in
            state.open = true
            defer { state.waiters = [] }
            return state.waiters
        }
        waiters.forEach { $0.resume() }
    }
}

/// A network status whose identity a test can compare.
final class TestNetworkStatus: NetworkStatus {
    private let available: Bool
    init(available: Bool) { self.available = available }
    var isAvailable: Bool { available }
    var isConstrained: Bool { false }
    func changes() -> AsyncStream<Void> { AsyncStream { $0.finish() } }
}

extension Fixture {
    /// An AppModel that cannot reach the network unless the test says so: a transport that
    /// fails any request, a network that reads unavailable, and a scratch image folder.
    @MainActor
    static func appModel(
        catalog: () throws -> CatalogStore, userDatabase: () throws -> UserDatabase, eventLog: () throws -> EventLog,
        exportDirectory: URL? = nil,
        transport: any ScryfallTransport = StubTransport(.unexpected),
        network: any NetworkStatus = FixedNetworkStatus(available: false),
        imageDirectory: URL? = nil
    ) throws -> AppModel {
        let images = try imageDirectory ?? ScratchFolder().url
        guard let exportDirectory else {
            // AppModel's own default export directory.
            return AppModel(
                catalog: catalog, userDatabase: userDatabase, eventLog: eventLog,
                refreshTransport: transport, networkStatus: network, imageDirectory: images)
        }
        return AppModel(
            catalog: catalog, userDatabase: userDatabase, eventLog: eventLog, exportDirectory: exportDirectory,
            refreshTransport: transport, networkStatus: network, imageDirectory: images)
    }

    /// A bundled print the test can own.
    static func knownPrint(_ catalog: CatalogStore) async throws -> CatalogPrint {
        let hit = try #require(try await catalog.searchNames(prefix: "lightning", limit: 1).first)
        return try #require(try await catalog.catalogPrints(oracleID: hit.oracleID).first)
    }

    /// An in-memory user database holding one copy of each of `printIDs`.
    static func database(owning printIDs: [UUID?]) async throws -> UserDatabase {
        let database = try UserDatabase.inMemory()
        try await database.writer.write { db in
            for id in printIDs { try copy(printID: id).insert(db) }
        }
        return database
    }

    static var marketingVersion: String {
        Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "?"
    }
}

@MainActor
struct AppModelMembersTests {
    @Test func everyStoreReadyBuildsEveryMember() async throws {
        let folder = try ScratchFolder()
        let images = try ScratchFolder()
        let network = TestNetworkStatus(available: false)
        let model = try Fixture.appModel(
            catalog: { try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash) },
            userDatabase: { try .inMemory() }, eventLog: { try Fixture.eventLog() },
            transport: StubTransport(), network: network, imageDirectory: images.url)
        #expect(model.effectiveCatalog?.isCatalogAvailable == true)
        #expect(model.collection != nil)
        #expect(model.catalogSearch != nil)
        #expect(model.refresher != nil)
        #expect(model.images != nil)
        #expect(model.toasts.current == nil)
        #expect(model.networkStatus as AnyObject === network)
    }

    @Test func launchStartsNoRefreshAndAColdStartStartsOneScheduleRun() async throws {
        let folder = try ScratchFolder()
        let log = try Fixture.eventLog()
        let catalog = try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash)
        let print = try await Fixture.knownPrint(catalog)
        let database = try await Fixture.database(owning: [print.id])
        let transport = StubTransport()
        let model = try Fixture.appModel(
            catalog: { catalog }, userDatabase: { database }, eventLog: { log },
            transport: transport, network: TestNetworkStatus(available: true))

        await model.launch()
        try await Task.sleep(for: .milliseconds(300))
        #expect(transport.requests.isEmpty)                  // launch() never calls the refresher

        model.sceneBecameActive()                            // the cold start
        try await waitForRefreshDone(log)
        model.sceneBecameActive()                            // inactive to active: no new run
        try await Task.sleep(for: .milliseconds(300))

        #expect(transport.requests.count == 1)
        #expect(transport.requests.first?.url?.path == "/cards/collection")
        #expect(transport.requests.first?.value(forHTTPHeaderField: "User-Agent") == "Grimoire-iOS/\(Fixture.marketingVersion)")
        let done = try await refreshDone(log)
        #expect(done.count == 1)
        let payload = try Fixture.payload(try #require(done.first))
        #expect(payload["trigger"] as? String == "schedule")
        #expect(payload["outcome"] as? String == "completed")
        #expect(payload["requested"] as? Int == 1)
        #expect(payload["updated"] as? Int == 0)
        #expect(payload["not_found"] as? Int == 1)
        #expect(payload["batches"] as? Int == 1)
        #expect((payload["duration_ms"] as? Int).map { $0 >= 0 } == true)
    }

    @Test func enteringTheBackgroundInterruptsTheRunAndRecordsIt() async throws {
        let folder = try ScratchFolder()
        let log = try Fixture.eventLog()
        let catalog = try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash)
        let database = try await Fixture.database(owning: [try await Fixture.knownPrint(catalog).id])
        let transport = StubTransport(.hold)
        let model = try Fixture.appModel(
            catalog: { catalog }, userDatabase: { database }, eventLog: { log },
            transport: transport, network: TestNetworkStatus(available: true))
        model.sceneBecameActive()
        try await waitUntil { transport.requests.count == 1 }

        await model.sceneEnteredBackground()
        try await waitForRefreshDone(log)
        let payload = try Fixture.payload(try #require(try await refreshDone(log).first))
        #expect(payload["trigger"] as? String == "schedule")
        #expect(payload["outcome"] as? String == "interrupted")
        #expect(payload["requested"] as? Int == 1)
    }

    @Test func theBackgroundRecordsTheStoppedRunBeforeItWritesTheLogAndOnlyOnce() async throws {
        let folder = try ScratchFolder()
        let log = try Fixture.eventLog()
        let catalog = try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash)
        let database = try await Fixture.database(owning: [try await Fixture.knownPrint(catalog).id])
        let transport = StubTransport(.hold)
        let model = try Fixture.appModel(
            catalog: { catalog }, userDatabase: { database }, eventLog: { log },
            transport: transport, network: TestNetworkStatus(available: true))
        model.sceneBecameActive()
        try await waitUntil { transport.requests.count == 1 }

        await model.sceneEnteredBackground()
        // Read without a flush: sceneEnteredBackground() wrote the refresh_done itself.
        let written = try await log.events(limit: 100).filter { $0.name == "refresh_done" }
        #expect(written.count == 1)
        #expect(try written.first.map(Fixture.payload)?["outcome"] as? String == "interrupted")
        try await Task.sleep(for: .milliseconds(300))        // time for the run listener to see the run too
        #expect(try await refreshDone(log).count == 1)
    }

    @Test func activationsAndBackgroundsReachTheRefresherOneAtATime() async throws {
        // Active, background, and active in one turn. The first activation's call waits at the
        // network gate; the background's and the second activation's calls must wait for it
        // rather than reach the refresher alongside it.
        let folder = try ScratchFolder()
        let log = try Fixture.eventLog()
        let catalog = try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash)
        let database = try await Fixture.database(owning: [try await Fixture.knownPrint(catalog).id])
        let transport = StubTransport(.hold)
        let network = GatedNetworkStatus()
        let model = try Fixture.appModel(
            catalog: { catalog }, userDatabase: { database }, eventLog: { log },
            transport: transport, network: network)
        model.scenePhaseChanged(to: .active)
        model.scenePhaseChanged(to: .background)
        model.scenePhaseChanged(to: .active)
        try await waitUntil { network.waiting == 1 }
        try await Task.sleep(for: .milliseconds(300))      // time for a second call to reach the gate
        #expect(network.waiting == 1)
        #expect(transport.requests.isEmpty)

        network.open()
        // The first run starts and the background interrupts it (before or after its request
        // goes out); the last activation then starts another run, which stays running.
        try await waitForRefreshDone(log)
        let done = try await refreshDone(log)
        #expect(done.count == 1)
        #expect(try Fixture.payload(try #require(done.first))["outcome"] as? String == "interrupted")
        let refresher = try #require(model.refresher)
        func isRunning() async -> Bool {
            if case .running = await refresher.status { return true }
            return false
        }
        let deadline = ContinuousClock.now + .seconds(5)
        while !(await isRunning()), ContinuousClock.now < deadline {
            try await Task.sleep(for: .milliseconds(20))
        }
        #expect(await isRunning())                          // the last activation started a run
        await model.refresher?.appEnteredBackground()        // ends the held run
    }

    @Test func theRefresherReadsTheModelsNetworkStatus() async throws {
        let folder = try ScratchFolder()
        let catalog = try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash)
        let database = try await Fixture.database(owning: [try await Fixture.knownPrint(catalog).id])
        let transport = StubTransport()
        let model = try Fixture.appModel(
            catalog: { catalog }, userDatabase: { database }, eventLog: { try Fixture.eventLog() },
            transport: transport, network: TestNetworkStatus(available: false))
        let refresher = try #require(model.refresher)
        model.sceneBecameActive()
        let deadline = ContinuousClock.now + .seconds(5)
        while await refresher.status != .waitingForNetwork, ContinuousClock.now < deadline {
            try await Task.sleep(for: .milliseconds(20))
        }
        #expect(await refresher.status == .waitingForNetwork)
        #expect(transport.requests.isEmpty)
    }

    @Test func aCatalogThatFailsLeavesACollectionWithEveryGroupUnpriced() async throws {
        let database = try await Fixture.database(owning: [UUID(), nil])
        let model = try Fixture.appModel(
            catalog: { throw Fixture.Failure() }, userDatabase: { database }, eventLog: { try Fixture.eventLog() })
        #expect(model.catalogSearch == nil)
        #expect(model.refresher == nil)
        #expect(model.effectiveCatalog?.isCatalogAvailable == false)
        let collection = try #require(model.collection)

        let snapshot = try await collection.snapshot(CollectionQuery())
        #expect(snapshot.groups.count == 2)
        #expect(snapshot.groups.allSatisfy { $0.valuation.status == .missingPrice && $0.printState == .catalogUnavailable })

        let first = try #require(snapshot.groups.first)
        let edited = try await collection.updateGroup(addressedCopyID: first.representativeID, GroupChanges(condition: .lightPlayed))
        #expect(edited.condition == .lightPlayed)
        #expect(try await collection.deleteGroup(addressedCopyID: edited.representativeID) == 1)
        await #expect(throws: CollectionError.catalogUnavailable) {
            try await collection.add(AddCopiesRequest(identity: .print(UUID()), source: .search))
        }
    }

    @Test func aUserDatabaseThatFailsLeavesSearchAndBundledPrices() async throws {
        let folder = try ScratchFolder()
        let catalog = try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash)
        let model = try Fixture.appModel(
            catalog: { catalog }, userDatabase: { throw Fixture.Failure() }, eventLog: { try Fixture.eventLog() })
        #expect(model.collection == nil)
        #expect(model.refresher == nil)
        let search = try #require(model.catalogSearch)
        let page = try await search.search(text: "lightning bolt", filters: CatalogSearchFilters())
        let row = try #require(page.rows.first { $0.name == "Lightning Bolt" })

        let effective = try #require(model.effectiveCatalog)
        let prints = try await effective.prints(oracleID: row.oracleID)
        #expect(!prints.isEmpty)
        #expect(prints.allSatisfy { $0.prices == $0.base.prices && $0.refreshState == .base })
    }

    @Test func bothStoresFailingLeaveNoEffectiveCatalog() throws {
        let network = TestNetworkStatus(available: false)
        let model = try Fixture.appModel(
            catalog: { throw Fixture.Failure() }, userDatabase: { throw Fixture.Failure() }, eventLog: { try Fixture.eventLog() },
            network: network)
        #expect(model.effectiveCatalog == nil)
        #expect(model.collection == nil)
        #expect(model.catalogSearch == nil)
        #expect(model.refresher == nil)
        #expect(model.networkStatus as AnyObject === network)   // present without a refresher
    }

    @Test func theImageCacheUsesTheTransportAndTheFolderItIsGiven() async throws {
        let images = try ScratchFolder()
        let transport = StubTransport()
        let model = try Fixture.appModel(
            catalog: { throw Fixture.Failure() }, userDatabase: { throw Fixture.Failure() }, eventLog: { try Fixture.eventLog() },
            transport: transport, network: FixedNetworkStatus(available: true), imageDirectory: images.url)
        let url = try #require(URL(string: "https://cards.scryfall.io/normal/front/a/b/\(UUID().uuidString.lowercased()).jpg"))
        #expect(await model.images?.data(for: url) == StubTransport.png)
        #expect(transport.requests.map(\.url) == [url])
        #expect(transport.requests.first?.value(forHTTPHeaderField: "User-Agent") == "Grimoire-iOS/\(Fixture.marketingVersion)")
        #expect(try FileManager.default.contentsOfDirectory(atPath: images.url.path).count == 1)
    }

    @Test func noImageDirectoryMeansTheCachesFolder() async throws {
        // AppModel itself, not the fixture: the fixture always gives a scratch folder.
        let model = AppModel(
            catalog: { throw Fixture.Failure() }, userDatabase: { throw Fixture.Failure() }, eventLog: { try Fixture.eventLog() },
            refreshTransport: StubTransport(), networkStatus: FixedNetworkStatus(available: true))
        let url = try #require(URL(string: "https://cards.scryfall.io/normal/front/a/b/\(UUID().uuidString.lowercased()).jpg"))
        #expect(await model.images?.data(for: url) == StubTransport.png)
        let caches = try FileManager.default.url(for: .cachesDirectory, in: .userDomainMask, appropriateFor: nil, create: false)
        let hex = SHA256.hash(data: Data(url.absoluteString.utf8)).map { String(format: "%02x", $0) }.joined()
        let file = caches.appending(path: "Grimoire/CardImages/\(hex).jpg")
        #expect(FileManager.default.fileExists(atPath: file.path))
        try? FileManager.default.removeItem(at: file)
    }

    private func refreshDone(_ log: EventLog) async throws -> [StoredEvent] {
        try await Fixture.events(log).filter { $0.name == "refresh_done" }
    }

    /// Waits until `log` holds a `refresh_done`, or 5 seconds pass.
    private func waitForRefreshDone(_ log: EventLog) async throws {
        let deadline = ContinuousClock.now + .seconds(5)
        while try await refreshDone(log).isEmpty {
            guard ContinuousClock.now < deadline else {
                Issue.record("Timed out waiting for refresh_done")
                return
            }
            try await Task.sleep(for: .milliseconds(20))
        }
    }
}
