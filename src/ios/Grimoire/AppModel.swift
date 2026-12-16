// The app model (design, Decision 12 and Interfaces, "App Model"): it owns the bundled
// catalog, the user database, and the usage log, each opened at creation and each failing on
// its own, and it is the only place app code records a usage event. Change
// add-ios-catalog-and-collection (Decision 19) adds the services built on those stores, each
// nil when a store it needs failed, and tells the catalog refresher about each activation and
// background.
import Foundation
import GrimoireCollection
import GrimoireData
import GrimoireEvents
import Observation
import SwiftUI

enum CatalogState: Equatable { case ready(CatalogManifest), unavailable }
enum CollectionStoreState: Equatable { case ready, unavailable(UserDatabaseError) }

@MainActor @Observable
final class AppModel {
    private(set) var catalogState: CatalogState
    private(set) var collectionState: CollectionStoreState
    private(set) var usageLogAvailable: Bool
    /// Rises after each `record(_:)` and when `launch()` finishes; `UsageLogSection` reloads
    /// its count on it.
    private(set) var usageLogRevision = 0

    /// GrimoireApp's one reading of GRIMOIRE_UI_TESTING; always false in Release.
    let uiTesting: Bool
    /// Where Export Usage Log writes its file: the temporary directory, or under the UI test
    /// switch the folder GRIMOIRE_UI_TESTING_EXPORT_DIRECTORY names.
    let exportDirectory: URL

    @ObservationIgnored private let catalogStore: CatalogStore?
    @ObservationIgnored private let userStore: UserDatabase?
    @ObservationIgnored private let log: EventLog?
    @ObservationIgnored private var launched = false
    @ObservationIgnored private var becameActive = false
    /// Set when the scene enters the background, cleared by the next activation, so an
    /// inactive-to-active change (Control Center, a system alert) records no app_opened.
    @ObservationIgnored private var backgroundedSinceActive = false
    /// The Task the latest background started, so a test can await it.
    @ObservationIgnored private(set) var backgroundWork: Task<Void, Never>?

    /// Nil unless `catalogState` is `.ready`.
    var catalog: CatalogStore? { catalogStore }
    /// Nil unless `collectionState` is `.ready`.
    var userDatabase: UserDatabase? { userStore }
    /// Nil unless `usageLogAvailable`.
    var eventLog: EventLog? { log }

    /// Prints with their refreshed values; nil only when the catalog and the user database
    /// both failed. Without the user database it has no overlay and gives bundled values.
    let effectiveCatalog: EffectiveCatalog?
    /// Nil when the user database is unavailable. With the catalog unavailable it still lists,
    /// edits, deletes, and undoes, with every group unpriced, and refuses adds.
    let collection: CollectionService?
    /// Nil when the catalog is unavailable.
    let catalogSearch: CatalogSearch?
    /// Nil unless the catalog and the user database are both ready.
    let refresher: CatalogRefresher?
    /// Nil when the image folder cannot be created; images then show their placeholder.
    let images: CardImageCache?
    let toasts = ToastCenter()
    /// The network status the refresher was given, present even without a refresher.
    let networkStatus: any NetworkStatus

    /// The latest call to the refresher; each call starts after the one before it returns, so
    /// the refresher hears activations and backgrounds in the order they happened.
    @ObservationIgnored private var refresherCalls: Task<Void, Never>?
    /// Records `refresh_done` for each run the refresher ends.
    @ObservationIgnored private var refreshRecording: Task<Void, Never>?
    /// The last run whose `refresh_done` was recorded, and one the background recorded before
    /// the run listener saw it, so each run is recorded once.
    @ObservationIgnored private var lastRunRecorded: RefreshRunSummary?
    @ObservationIgnored private var runRecordedEarly: RefreshRunSummary?

    /// The app's marketing version (`CFBundleShortVersionString`, from `MARKETING_VERSION`),
    /// which the refresher and the image cache send in their `User-Agent`.
    static var marketingVersion: String {
        Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "?"
    }

    /// Opens each store with its factory. A factory that throws leaves its store unavailable
    /// and the others working. `refreshTransport` serves the refresher and the image cache;
    /// a nil `imageDirectory` means `Library/Caches/Grimoire/CardImages/`.
    init(catalog: () throws -> CatalogStore = { try .bundled() },
         userDatabase: () throws -> UserDatabase = { try .openDefault() },
         eventLog: () throws -> EventLog,
         uiTesting: Bool = false,
         exportDirectory: URL = FileManager.default.temporaryDirectory,
         refreshTransport: any ScryfallTransport = URLSessionScryfallTransport(),
         networkStatus: any NetworkStatus = SystemNetworkStatus(),
         imageDirectory: URL? = nil) {
        self.uiTesting = uiTesting
        self.exportDirectory = exportDirectory
        self.networkStatus = networkStatus

        if let store = try? catalog() {
            catalogStore = store
            catalogState = .ready(store.manifest)
        } else {
            catalogStore = nil
            catalogState = .unavailable
        }

        do {
            userStore = try userDatabase()
            collectionState = .ready
        } catch {
            userStore = nil
            collectionState = .unavailable(error as? UserDatabaseError ?? .unreadable)
        }

        log = try? eventLog()
        usageLogAvailable = log != nil

        let appVersion = Self.marketingVersion
        let effective = catalogStore == nil && userStore == nil
            ? nil : EffectiveCatalog(catalog: catalogStore, user: userStore)
        effectiveCatalog = effective
        if let userStore, let effective {
            collection = CollectionService(user: userStore, catalog: effective)
        } else {
            collection = nil
        }
        catalogSearch = catalogStore.map { CatalogSearch(catalog: $0) }
        if catalogStore != nil, let userStore, let effective {
            refresher = CatalogRefresher(
                catalog: effective, user: userStore, transport: refreshTransport, network: networkStatus,
                appVersion: appVersion)
        } else {
            refresher = nil
        }
        images = Self.openImages(in: imageDirectory, transport: refreshTransport, appVersion: appVersion)

        if let refresher {
            // Subscribed before any call to the refresher, so no run ends unrecorded.
            let runs = Task { await refresher.completedRuns() }
            refresherCalls = Task { _ = await runs.value }
            refreshRecording = Task { [weak self] in
                for await summary in await runs.value {
                    guard let self else { return }
                    self.recordRun(summary, early: false)
                }
            }
        }
    }

    private static func openImages(in directory: URL?, transport: any ScryfallTransport, appVersion: String) -> CardImageCache? {
        guard let directory else { return try? CardImageCache.openDefault(transport: transport, appVersion: appVersion) }
        guard (try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)) != nil else { return nil }
        return CardImageCache(directory: directory, transport: transport, appVersion: appVersion)
    }

    /// Runs `call` on the refresher once every earlier call has returned; nil without a refresher.
    @discardableResult
    private func callRefresher(_ call: @escaping @Sendable (CatalogRefresher) async -> Void) -> Task<Void, Never>? {
        guard let refresher else { return nil }
        let previous = refresherCalls
        let task = Task {
            await previous?.value
            await call(refresher)
        }
        refresherCalls = task
        return task
    }

    /// Records `refresh_done` for `summary` once: from the run listener, or `early`, from the
    /// background, which must record it before it writes the log.
    private func recordRun(_ summary: RefreshRunSummary, early: Bool) {
        if early {
            guard summary != lastRunRecorded else { return }
            runRecordedEarly = summary
        } else if summary == runRecordedEarly {
            runRecordedEarly = nil
            return
        }
        lastRunRecorded = summary
        record(RefreshDone(summary))
    }

    /// Records `event` in the usage log and raises `usageLogRevision`. The only way app code
    /// records an event; does nothing when the log is unavailable.
    func record(_ event: some UsageEvent) {
        guard let log else { return }
        log.record(event)
        usageLogRevision += 1
    }

    /// Once per process: when the catalog and the user database are both ready, reconciles
    /// them and records `catalog_updated` if the catalog changed. Never records `app_opened`.
    func launch() async {
        guard !launched else { return }
        launched = true
        defer { usageLogRevision += 1 }
        guard let catalogStore, let userStore else { return }
        // A reconcile that throws records nothing; the next launch tries again, since the
        // new hash is recorded only after the copies are counted.
        guard let result = try? await userStore.reconcile(with: catalogStore), result.catalogChanged else { return }
        record(CatalogUpdated(
            printCount: catalogStore.manifest.counts.prints,
            unresolvedCopies: result.unresolvedCopies,
            firstInstall: result.firstInstall))
    }

    /// Records `app_opened` on the first activation in this process and on each return from
    /// the background, and on no other activation. `cold_start` is true on the first,
    /// whether or not `launch()` has finished; `new_session` comes from the log. The same
    /// activations tell the refresher, which may start a `schedule` run: a cold start, which
    /// `launch()` does not tell it, starts at most one.
    func sceneBecameActive() {
        let coldStart = !becameActive
        guard coldStart || backgroundedSinceActive else { return }
        becameActive = true
        backgroundedSinceActive = false
        callRefresher { await $0.appBecameActive() }
        guard let log else { return }
        Task {
            let newSession = await log.appBecameActive(coldStart: coldStart)
            record(AppOpened(coldStart: coldStart, newSession: newSession))
        }
    }

    /// GrimoireApp's scene phase handler: `.active` calls `sceneBecameActive()`, and
    /// `.background` notes the background at once, then starts `sceneEnteredBackground()` in a
    /// Task, so an activation that arrives before that Task runs still records `app_opened`.
    /// That Task takes its place among the refresher's calls at once, so an activation's call
    /// waits for it.
    func scenePhaseChanged(to phase: ScenePhase) {
        switch phase {
        case .active:
            sceneBecameActive()
        case .background:
            backgroundedSinceActive = true
            let previous = refresherCalls
            let work = Task {
                await previous?.value
                await sceneEnteredBackground()
            }
            backgroundWork = work
            if refresher != nil { refresherCalls = work }
        default:
            break
        }
    }

    /// Stops a refresh run in progress as `interrupted` and records its `refresh_done` once it
    /// ends, notes the background time for sessions, then waits until every event recorded so
    /// far is written. It does not mark the background: `scenePhaseChanged(to:)` does that at
    /// once, and this runs in a Task that can start after the next activation.
    func sceneEnteredBackground() async {
        if let refresher {
            await refresher.appEnteredBackground()
            if let summary = await refresher.stoppedRun() { recordRun(summary, early: true) }
        }
        guard let log else { return }
        await log.appEnteredBackground()
        await log.flush()
    }
}

extension RefreshDone {
    /// The event for a run the refresher ended.
    init(_ summary: RefreshRunSummary) {
        let trigger: Trigger = switch summary.trigger {
        case .schedule: .schedule
        case .manual: .manual
        case .view: .view
        }
        let outcome: Outcome = switch summary.outcome {
        case .completed: .completed
        case .offline: .offline
        case .rateLimited: .rateLimited
        case .failed: .failed
        case .interrupted: .interrupted
        }
        let milliseconds = (summary.finishedAt.timeIntervalSince(summary.startedAt) * 1_000).rounded()
        self.init(
            trigger: trigger, outcome: outcome, requested: summary.requested, updated: summary.updated,
            notFound: summary.notFound, batches: summary.batches, durationMs: max(0, Int(milliseconds)))
    }
}
