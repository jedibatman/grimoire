// The Search tab (change add-ios-catalog-and-collection, Decisions 3, 4, 15, and 19, and Global
// Constraints, "App Strings"): the catalog search field, the filter sheet, one row per card with
// its print count and the owner's copies, the recently viewed cards when idle, the no-results
// state, and the catalog problem when the catalog could not be opened. A row opens card detail.
import GrimoireData
import GrimoireEvents
import SwiftUI

/// Card detail for one card, from the Search tab or another screen.
struct CardRoute: Hashable {
    let oracleID: UUID
    /// The print the filled Add To Collection adds; nil lets card detail pick it.
    let representativePrintID: UUID?
    let source: CardViewed.Source
}

struct CatalogSearchView: View {
    static let title = "Search"
    static let prompt = "Search The Catalog"
    static let recentlyViewed = "Recently Viewed"

    private let appModel: AppModel
    @State private var model: CatalogSearchModel
    @State private var showingFilters = false

    init(appModel: AppModel) {
        self.appModel = appModel
        _model = State(initialValue: CatalogSearchModel(appModel: appModel))
    }

    var body: some View {
        NavigationStack {
            content
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(Color.grimoire.bg)
                .navigationTitle(Self.title)
                .navigationDestination(for: CardRoute.self) { route in
                    CardDetailView(appModel: appModel, route: route)
                }
                .searchable(
                    text: Binding(get: { model.text }, set: { model.updateText($0) }),
                    placement: .navigationBarDrawer(displayMode: .always), prompt: Self.prompt)
                .toolbar {
                    if appModel.catalogSearch != nil {
                        ToolbarItem(placement: .topBarTrailing) {
                            Button {
                                showingFilters = true
                            } label: {
                                Label(
                                    SearchFilterSheet.title,
                                    systemImage: model.filters.count > 0
                                        ? "line.3.horizontal.decrease.circle.fill" : "line.3.horizontal.decrease.circle")
                            }
                        }
                    }
                }
                .sheet(isPresented: $showingFilters) {
                    SearchFilterSheet(model: model, symbolTable: model.symbolTable)
                }
                .task { await model.appear() }
                .task {
                    guard let collection = appModel.collection else { return }
                    for await _ in collection.changes() {
                        await model.collectionChanged()
                    }
                }
        }
    }

    @ViewBuilder
    private var content: some View {
        switch model.phase {
        case .catalogUnavailable:
            message(SettingsView.catalogProblem)
        case .idle:
            if model.recent.isEmpty {
                message(CatalogSearchModel.idleSentence)
            } else {
                List {
                    Section {
                        ForEach(model.recent) { row in
                            link(row)
                        }
                    } header: {
                        Text(Self.recentlyViewed)
                            .font(.typeHeadline)
                            .foregroundStyle(Color.grimoire.textStrong)
                            .textCase(nil)
                    }
                }
                .scrollContentBackground(.hidden)
            }
        case .searching:
            ProgressView()
        case .results:
            List {
                ForEach(model.rows) { row in
                    link(row)
                        .onAppear {
                            if row.id == model.rows.last?.id {
                                Task { await model.loadMore() }
                            }
                        }
                }
            }
            .scrollContentBackground(.hidden)
        case .noResults:
            ContentUnavailableView {
                Label(CatalogSearchModel.noResultsTitle, systemImage: "magnifyingglass")
            } description: {
                Text(CatalogSearchModel.noResultsSentence(model.shownText))
            }
        }
    }

    private func link(_ row: CardRow) -> some View {
        NavigationLink(value: CardRoute(oracleID: row.oracleID, representativePrintID: row.representativePrintID, source: .search)) {
            CardRowView(row: row, symbolTable: model.symbolTable, owned: model.ownedText(for: row.oracleID))
        }
        .listRowBackground(Color.grimoire.surface)
    }

    private func message(_ text: String) -> some View {
        Text(text)
            .font(.typeBody)
            .foregroundStyle(Color.grimoire.muted)
            .multilineTextAlignment(.center)
            .padding(Padding.page)
    }
}

/// A card in the Search tab's list: name, mana cost, type line, print count, and the owner's
/// copies once known. At accessibility sizes the print count and the copies stack.
struct CardRowView: View {
    let row: CardRow
    let symbolTable: CatalogSymbolTable
    let owned: String?

    @Environment(\.dynamicTypeSize) private var dynamicTypeSize

    var body: some View {
        VStack(alignment: .leading, spacing: Spacing.xxs) {
            Text(row.name)
                .font(.typeHeadline)
                .foregroundStyle(Color.grimoire.textStrong)
            if let manaCost = row.manaCost, !manaCost.trimmingCharacters(in: .whitespaces).isEmpty {
                SymbolText(manaCost, table: symbolTable, textStyle: .subheadline)
                    .font(.typeSmall)
            }
            if let typeLine = row.typeLine, !typeLine.isEmpty {
                Text(typeLine)
                    .font(.typeSmall)
                    .foregroundStyle(Color.grimoire.muted)
            }
            let layout = dynamicTypeSize.isAccessibilitySize
                ? AnyLayout(VStackLayout(alignment: .leading, spacing: Spacing.xxs))
                : AnyLayout(HStackLayout(spacing: Spacing.md))
            layout {
                Text(row.printCountText)
                if !dynamicTypeSize.isAccessibilitySize { Spacer(minLength: 0) }
                if let owned {
                    Text(owned)
                }
            }
            .font(.typeSmall)
            .foregroundStyle(Color.grimoire.text)
        }
        .padding(.vertical, Spacing.xxs)
        .frame(minHeight: Size.controlHeight)
    }
}
