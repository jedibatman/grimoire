// The four tabs (design, Decision 12 and Global Constraints, "Tabs" and "App Strings"). The
// raw value is what @SceneStorage("selectedTab") stores, and equals the tab's event token.
import GrimoireEvents

enum AppTab: String, CaseIterable, Identifiable {
    case collection, search, scan, settings

    var id: Self { self }

    var title: String {
        switch self {
        case .collection: "Collection"
        case .search: "Search"
        case .scan: "Scan"
        case .settings: "Settings"
        }
    }

    /// The SF Symbol shown in the tab bar.
    var symbol: String {
        switch self {
        case .collection: "square.stack.3d.up"
        case .search: "magnifyingglass"
        case .scan: "camera.viewfinder"
        case .settings: "gearshape"
        }
    }

    /// The `tab` token of `tab_selected`.
    var eventToken: TabSelected.Tab {
        switch self {
        case .collection: .collection
        case .search: .search
        case .scan: .scan
        case .settings: .settings
        }
    }

    /// The sentence a tab whose tool is not built yet shows; nil for Settings.
    var placeholder: String? {
        switch self {
        case .collection: "The collection is not built yet."
        case .search: "Catalog search is not built yet."
        case .scan: "Scanning is not built yet."
        case .settings: nil
        }
    }

    /// Shown on the Collection tab, in place of its content, when the user database is refused.
    static let collectionUnavailable =
        "Your collection could not be opened. Nothing in it was changed. Install the newest Grimoire build from Xcode."

    /// What the tab shows under its title: the collection-unavailable sentence on Collection
    /// when the collection store is refused, and otherwise the placeholder.
    @MainActor
    func message(in model: AppModel) -> String? {
        if self == .collection, case .unavailable = model.collectionState {
            return Self.collectionUnavailable
        }
        return placeholder
    }
}
