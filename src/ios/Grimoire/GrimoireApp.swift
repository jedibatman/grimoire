// The app's composition (design, Interfaces, "App Model"): one AppModel for the process,
// launched from the root view's task and told about each scene phase change.
import GrimoireData
import GrimoireEvents
import SwiftUI

@main
struct GrimoireApp: App {
    @State private var appModel: AppModel
    @Environment(\.scenePhase) private var scenePhase

    init() {
        let version = Bundle.main.appVersion
        #if DEBUG
        // Read once, here only: later code reads appModel.uiTesting. A Release build has no switch.
        let uiTesting = ProcessInfo.processInfo.environment["GRIMOIRE_UI_TESTING"] == "1"
        #else
        let uiTesting = false
        #endif
        if uiTesting {
            // Empty stores in memory and the real bundled catalog, so every UI-test launch
            // starts from the same state.
            _appModel = State(initialValue: AppModel(
                userDatabase: { try .inMemory() },
                eventLog: { try .inMemory(appVersion: version) },
                uiTesting: true))
        } else {
            _appModel = State(initialValue: AppModel(eventLog: { try .openDefault(appVersion: version) }))
        }
    }

    var body: some Scene {
        WindowGroup {
            RootTabView()
                .environment(appModel)
                .task { await appModel.launch() }
                .onChange(of: scenePhase, initial: true) { _, phase in
                    switch phase {
                    case .active:
                        appModel.sceneBecameActive()
                    case .background:
                        Task { await appModel.sceneEnteredBackground() }
                    default:
                        break
                    }
                }
        }
    }
}

extension Bundle {
    /// "<CFBundleShortVersionString> (<CFBundleVersion>)", as the usage log and Settings show it.
    var appVersion: String {
        let short = object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "?"
        let build = object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? "?"
        return "\(short) (\(build))"
    }
}
