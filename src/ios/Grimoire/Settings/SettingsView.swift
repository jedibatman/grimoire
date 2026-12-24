// Settings (design, Decision 12 and Global Constraints, "App Strings"): the bundled catalog's
// facts from its manifest, catalog refresh and the image cache (change
// add-ios-catalog-and-collection, Decision 19), the Usage Log, the Import And Export screen
// (change add-ios-collection-portability, Decision 12), and About. It opens whatever state the
// stores are in.
import GrimoireData
import SwiftUI

struct SettingsView: View {
    @Environment(AppModel.self) private var appModel

    struct CatalogRow: Equatable, Identifiable {
        let label: String, value: String
        var id: String { label }
    }

    static let catalogProblem = "The card catalog could not be opened. Reinstall Grimoire from Xcode."

    /// The Catalog section's rows. Both dates are the seed's source date, as a medium date in
    /// UTC; the counts have grouping separators.
    static func catalogRows(_ manifest: CatalogManifest) -> [CatalogRow] {
        let source = manifest.seed.sourceUpdatedAt
        var style = Date.FormatStyle(date: .abbreviated, time: .omitted)
        style.timeZone = TimeZone(identifier: "UTC") ?? .gmt
        let date = (try? Date(source, strategy: .iso8601)).map { $0.formatted(style) } ?? source
        return [
            CatalogRow(label: "Card Data From", value: date),
            CatalogRow(label: "Prices From", value: date),
            CatalogRow(label: "Cards", value: manifest.counts.oracleCards.formatted()),
            CatalogRow(label: "Printings", value: manifest.counts.prints.formatted()),
            CatalogRow(label: "Sets", value: manifest.counts.sets.formatted()),
        ]
    }

    var body: some View {
        List {
            Section {
                switch appModel.catalogState {
                case .ready(let manifest):
                    ForEach(Self.catalogRows(manifest)) { row in
                        LabeledContent(row.label, value: row.value)
                    }
                case .unavailable:
                    Text(Self.catalogProblem)
                }
            } header: {
                Text("Catalog").textCase(nil)
            }

            if let refresher = appModel.refresher {
                CatalogRefreshSection(refresher: refresher, collection: appModel.collection)
            }
            if appModel.images != nil {
                ImageCacheSection(appModel: appModel)
            }

            UsageLogSection()

            Section {
                NavigationLink(PortabilityStrings.title) { ImportExportView() }
            } header: {
                Text("Data").textCase(nil)
            }

            Section {
                NavigationLink("About Grimoire") { AboutView() }
                LabeledContent("Version", value: Bundle.main.appVersion)
            } header: {
                Text("About").textCase(nil)
            }
        }
        .scrollContentBackground(.hidden)
        .background(Color.grimoire.bg)
        .navigationTitle(AppTab.settings.title)
    }
}
