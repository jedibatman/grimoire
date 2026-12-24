// The app's composition (design, Interfaces, "App Model"): one AppModel for the process,
// launched from the root view's task and told about each scene phase change, and one
// PortabilityModel made from it (change add-ios-collection-portability, Decision 11).
import GrimoireData
import GrimoireEvents
import SwiftUI

@main
struct GrimoireApp: App {
    @State private var appModel: AppModel
    @State private var portability: PortabilityModel
    @Environment(\.scenePhase) private var scenePhase

    init() {
        NavigationTitleStyle.apply()
        let appModel = Self.makeAppModel()
        _appModel = State(initialValue: appModel)
        _portability = State(initialValue: PortabilityModel(appModel: appModel))
    }

    private static func makeAppModel() -> AppModel {
        let version = Bundle.main.appVersion
        #if DEBUG
        // Read once, here only: later code reads appModel.uiTesting. A Release build holds
        // neither the switch nor the two test branches below.
        let environment = ProcessInfo.processInfo.environment
        if environment["GRIMOIRE_UI_TESTING"] == "1" {
            // Empty stores in memory and the real bundled catalog, so every UI-test launch
            // starts from the same state. GRIMOIRE_UI_TESTING_EXPORT_DIRECTORY, honoured only
            // here, names the folder Export Usage Log writes to, so a UI test can make the
            // write fail. No request leaves the app: the transport is offline, the network
            // reads as unavailable, so no refresh run starts, and images go to a new folder.
            let exportDirectory = environment["GRIMOIRE_UI_TESTING_EXPORT_DIRECTORY"]
                .map { URL(filePath: $0, directoryHint: .isDirectory) } ?? FileManager.default.temporaryDirectory
            let imageDirectory = FileManager.default.temporaryDirectory
                .appending(path: "grimoire-ui-test-images-\(UUID().uuidString)", directoryHint: .isDirectory)
            return AppModel(
                userDatabase: { try .inMemory() },
                eventLog: { try .inMemory(appVersion: version) },
                uiTesting: true,
                exportDirectory: exportDirectory,
                refreshTransport: OfflineScryfallTransport(),
                networkStatus: FixedNetworkStatus(available: false),
                imageDirectory: imageDirectory)
        }
        if environment["XCTestConfigurationFilePath"] != nil {
            // The app hosting GrimoireTests: the usual stores, but no request leaves the app,
            // since the transport is offline and the network reads as unavailable.
            return AppModel(
                eventLog: { try .openDefault(appVersion: version) },
                refreshTransport: OfflineScryfallTransport(),
                networkStatus: FixedNetworkStatus(available: false))
        }
        #endif
        return AppModel(eventLog: { try .openDefault(appVersion: version) })
    }

    var body: some Scene {
        WindowGroup {
            RootTabView()
                .portabilityFileOpening(portability)
                .environment(appModel)
                .task { await appModel.launch() }
                .onChange(of: scenePhase, initial: true) { _, phase in
                    appModel.scenePhaseChanged(to: phase)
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
