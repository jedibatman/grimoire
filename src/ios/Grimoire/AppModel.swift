// The app model (design, Decision 12 and Interfaces, "App Model"): it owns the bundled
// catalog, the user database, and the usage log, each opened at creation and each failing on
// its own, and it is the only place app code records a usage event.
import Foundation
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

    /// Opens each store with its factory. A factory that throws leaves its store unavailable
    /// and the others working.
    init(catalog: () throws -> CatalogStore = { try .bundled() },
         userDatabase: () throws -> UserDatabase = { try .openDefault() },
         eventLog: () throws -> EventLog,
         uiTesting: Bool = false,
         exportDirectory: URL = FileManager.default.temporaryDirectory) {
        self.uiTesting = uiTesting
        self.exportDirectory = exportDirectory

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
    /// whether or not `launch()` has finished; `new_session` comes from the log.
    func sceneBecameActive() {
        let coldStart = !becameActive
        guard coldStart || backgroundedSinceActive else { return }
        becameActive = true
        backgroundedSinceActive = false
        guard let log else { return }
        Task {
            let newSession = await log.appBecameActive(coldStart: coldStart)
            record(AppOpened(coldStart: coldStart, newSession: newSession))
        }
    }

    /// GrimoireApp's scene phase handler: `.active` calls `sceneBecameActive()`, and
    /// `.background` notes the background at once, then starts `sceneEnteredBackground()` in a
    /// Task, so an activation that arrives before that Task runs still records `app_opened`.
    func scenePhaseChanged(to phase: ScenePhase) {
        switch phase {
        case .active:
            sceneBecameActive()
        case .background:
            backgroundedSinceActive = true
            backgroundWork = Task { await sceneEnteredBackground() }
        default:
            break
        }
    }

    /// Notes the background time for sessions, then waits until every event recorded so far
    /// is written. It does not mark the background: `scenePhaseChanged(to:)` does that at once,
    /// and this runs in a Task that can start after the next activation.
    func sceneEnteredBackground() async {
        guard let log else { return }
        await log.appEnteredBackground()
        await log.flush()
    }
}
