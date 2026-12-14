// The four tabs of the shell (design, Decision 12 and Global Constraints, "Tabs" and "App
// Strings"): their order, titles, symbols, event tokens, and placeholder sentences.
import GrimoireEvents
import Testing

@testable import Grimoire

struct AppTabTests {
    @Test func tabsAreInTheDesignsOrder() {
        #expect(AppTab.allCases == [.collection, .search, .scan, .settings])
    }

    @Test(arguments: [
        (AppTab.collection, "Collection", "square.stack.3d.up", TabSelected.Tab.collection),
        (AppTab.search, "Search", "magnifyingglass", TabSelected.Tab.search),
        (AppTab.scan, "Scan", "camera.viewfinder", TabSelected.Tab.scan),
        (AppTab.settings, "Settings", "gearshape", TabSelected.Tab.settings),
    ])
    func tabMapsToItsTitleSymbolAndToken(_ tab: AppTab, title: String, symbol: String, token: TabSelected.Tab) {
        #expect(tab.title == title)
        #expect(tab.symbol == symbol)
        #expect(tab.eventToken == token)
    }

    @Test func restoredTabKeepsItsToken() {
        // @SceneStorage("selectedTab") stores the raw value; it is the event token.
        for tab in AppTab.allCases {
            #expect(AppTab(rawValue: tab.eventToken.rawValue) == tab)
        }
    }

    @Test func placeholdersSayTheToolIsNotBuilt() {
        #expect(AppTab.collection.placeholder == "The collection is not built yet.")
        #expect(AppTab.search.placeholder == "Catalog search is not built yet.")
        #expect(AppTab.scan.placeholder == "Scanning is not built yet.")
        #expect(AppTab.settings.placeholder == nil)
    }
}
