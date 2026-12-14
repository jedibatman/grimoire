// The tab bar (design, Decision 12): Collection, Search, Scan, and Settings, in that order.
// The last selected tab is restored from scene storage, and a first launch, or any launch
// under GRIMOIRE_UI_TESTING, opens Collection. Only a selection the reader makes records
// tab_selected; the restore does not.
import GrimoireEvents
import SwiftUI

struct RootTabView: View {
    @Environment(AppModel.self) private var appModel
    @SceneStorage("selectedTab") private var selectedTab: AppTab = .collection
    @State private var startedOnCollection = false

    var body: some View {
        TabView(selection: Binding(get: { selectedTab }, set: select)) {
            ForEach(AppTab.allCases) { tab in
                Tab(tab.title, systemImage: tab.symbol, value: tab) {
                    switch tab {
                    case .settings:
                        NavigationStack { SettingsView() }
                    case .collection, .search, .scan:
                        PlaceholderView(tab: tab)
                    }
                }
            }
        }
        .tint(Color.grimoire.accent)
        .onAppear {
            // UI tests start every launch on Collection rather than the restored tab.
            if appModel.uiTesting, !startedOnCollection {
                startedOnCollection = true
                selectedTab = .collection
            }
        }
    }

    /// A selection by the reader. Choosing the tab already shown records nothing.
    private func select(_ tab: AppTab) {
        guard tab != selectedTab else { return }
        selectedTab = tab
        appModel.record(TabSelected(tab: tab.eventToken))
    }
}
