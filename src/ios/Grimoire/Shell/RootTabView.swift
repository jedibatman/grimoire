// The tab bar (design, Decision 12): Collection, Search, Scan, and Settings, in that order.
// The last selected tab is restored from scene storage, and a first launch, or any launch
// under GRIMOIRE_UI_TESTING, opens Collection. Only a selection the reader makes records
// tab_selected; the restore does not. Change add-ios-catalog-and-collection shows the
// collection in the Collection tab, catalog search in the Search tab, and the toast host above
// the tab bar (Decision 17); the empty Collection's Search Cards selects Search as a tap would.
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
                    Group {
                        switch tab {
                        case .settings:
                            NavigationStack { SettingsView() }
                        case .collection:
                            CollectionView(appModel: appModel) { select(.search) }
                        case .search:
                            CatalogSearchView(appModel: appModel)
                        case .scan:
                            PlaceholderView(tab: tab)
                        }
                    }
                    .safeAreaInset(edge: .bottom) { ToastHost(center: appModel.toasts) }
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
