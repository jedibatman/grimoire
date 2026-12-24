// The Collection tab (change add-ios-catalog-and-collection, Decisions 11, 12, and 19, and
// Global Constraints, "App Strings"): the Value, Copies, and Unique Cards tiles and the value
// caption, which always describe the whole collection; the search, the sort menu, the filter
// sheet and its removable chips; one row per group with no image, which opens group detail;
// the Add Cards screen; Import And Export, in the menu and on the empty collection (change
// add-ios-collection-portability, Decision 12); and the loading, empty, no-match, and error
// states. Without the user database the tab says the collection could not be opened; without the
// catalog it lists every group unpriced under the catalog problem, and offers no Add.
import GrimoireCollection
import GrimoireData
import SwiftUI

/// Group detail for the group holding one copy.
struct GroupRoute: Hashable {
    let copyID: UUID
}

struct CollectionView: View {
    private let appModel: AppModel
    private let searchCards: () -> Void
    @State private var model: CollectionModel
    @State private var showingFilters = false
    @State private var showingQuickAdd = false
    @State private var showingDetails = false
    @State private var showingImportExport = false

    init(appModel: AppModel, searchCards: @escaping () -> Void) {
        self.appModel = appModel
        self.searchCards = searchCards
        _model = State(initialValue: CollectionModel(appModel: appModel))
    }

    private var canQuickAdd: Bool {
        appModel.collection != nil && appModel.effectiveCatalog?.isCatalogAvailable == true
    }

    var body: some View {
        NavigationStack {
            Group {
                if appModel.collection == nil {
                    message(AppTab.collectionUnavailable)
                } else {
                    content
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(Color.grimoire.bg)
            .navigationTitle(CollectionModel.title)
            .navigationDestination(for: GroupRoute.self) { route in
                GroupDetailView(appModel: appModel, route: route)
            }
            .navigationDestination(for: CardRoute.self) { route in
                CardDetailView(appModel: appModel, route: route)
            }
            .navigationDestination(isPresented: $showingImportExport) { ImportExportView() }
            .toolbar { toolbar }
            .sheet(isPresented: $showingFilters) {
                CollectionFilterSheet(model: model)
            }
            .sheet(isPresented: $showingQuickAdd) {
                QuickAddSheet(appModel: appModel)
            }
            .task { await model.load() }
            .task { await model.observeChanges() }
        }
    }

    @ToolbarContentBuilder
    private var toolbar: some ToolbarContent {
        if model.phase == .ready {
            ToolbarItem(placement: .topBarLeading) { menu }
        }
        if model.phase == .ready, !model.isEmpty {
            ToolbarItem(placement: .topBarTrailing) {
                Button {
                    showingFilters = true
                } label: {
                    Label(
                        CollectionFilterSheet.title,
                        systemImage: model.filterCount > 0
                            ? "line.3.horizontal.decrease.circle.fill" : "line.3.horizontal.decrease.circle")
                }
            }
        }
        if canQuickAdd {
            // Splits Filters and Add, which iOS would otherwise draw in one glass capsule
            // (change shorten-ios-add-labels, Decision 4).
            if model.phase == .ready, !model.isEmpty {
                ToolbarSpacer(.fixed, placement: .topBarTrailing)
            }
            ToolbarItem(placement: .topBarTrailing) {
                Button {
                    showingQuickAdd = true
                } label: {
                    Label(QuickAddModel.addLabel, systemImage: "plus")
                }
            }
        }
    }

    /// Sort and Import And Export. An empty collection has nothing to sort, so there the menu is
    /// named for what it holds.
    private var menu: some View {
        Menu {
            if !model.isEmpty {
                Picker(selection: Binding(get: { model.sort }, set: { sort in Task { await model.setSort(sort) } })) {
                    ForEach([CollectionSort.name, .value, .recent], id: \.self) { sort in
                        Text(CollectionModel.sortLabel(sort)).tag(sort)
                    }
                } label: {
                    Text("Sort")
                }
            }
            Section {
                Button(PortabilityStrings.title) { showingImportExport = true }
            }
        } label: {
            if model.isEmpty {
                Label(PortabilityStrings.title, systemImage: "square.and.arrow.down")
            } else {
                Label("Sort", systemImage: "arrow.up.arrow.down")
            }
        }
    }

    @ViewBuilder
    private var content: some View {
        switch model.phase {
        case .loading:
            ProgressView(CollectionModel.loadingText)
        case .failed:
            ContentUnavailableView {
                Label(CollectionModel.errorTitle, systemImage: "exclamationmark.triangle")
            } actions: {
                Button("Try Again") { Task { await model.tryAgain() } }
                    .buttonStyle(.borderedProminent)
                    .tint(Color.grimoire.accent)
                Button("Details") { showingDetails = true }
            }
            .alert(CollectionModel.errorTitle, isPresented: $showingDetails) {
                Button("OK", role: .cancel) {}
            } message: {
                Text(model.errorDetails ?? "")
            }
        case .ready:
            if model.isEmpty {
                VStack(spacing: Spacing.lg) {
                    catalogProblem
                    CollectionEmptyState(action: searchCards) { showingImportExport = true }
                }
            } else {
                list
            }
        }
    }

    private var list: some View {
        List {
            Section {
                StatTiles(model: model)
                if let caption = model.valueCaption {
                    Text(caption)
                        .font(.typeSmall)
                        .foregroundStyle(Color.grimoire.muted)
                }
                catalogProblem
                if model.filterCount > 0 {
                    FilterChips(model: model)
                }
                if let status = model.searchStatus {
                    Text(status)
                        .font(.typeSmall)
                        .foregroundStyle(Color.grimoire.text)
                }
            }
            .listRowBackground(Color.grimoire.surface)
            if model.groups.isEmpty {
                Section { noMatch }
                    .listRowBackground(Color.grimoire.surface)
            } else {
                Section {
                    ForEach(model.groups) { group in
                        NavigationLink(value: GroupRoute(copyID: group.representativeID)) {
                            GroupRowView(group: group)
                        }
                    }
                }
                .listRowBackground(Color.grimoire.surface)
            }
        }
        .scrollContentBackground(.hidden)
        .searchable(
            text: Binding(get: { model.text }, set: { model.updateText($0) }),
            placement: .navigationBarDrawer(displayMode: .always), prompt: CollectionModel.prompt)
    }

    @ViewBuilder
    private var catalogProblem: some View {
        if appModel.effectiveCatalog?.isCatalogAvailable != true {
            Label(SettingsView.catalogProblem, systemImage: "exclamationmark.triangle")
                .font(.typeSmall)
                .foregroundStyle(Color.grimoire.warningText)
        }
    }

    private var noMatch: some View {
        VStack(spacing: Spacing.sm) {
            Text(CollectionModel.noMatchTitle)
                .font(.typeHeadline)
                .foregroundStyle(Color.grimoire.textStrong)
            if let sentence = model.noMatchSentence {
                Text(sentence)
                    .font(.typeBody)
                    .foregroundStyle(Color.grimoire.text)
                Button("Clear Search") { model.clearSearch() }
                    .frame(minHeight: Size.controlHeight)
            } else {
                Button("Clear Filters") { Task { await model.clearFilters() } }
                    .frame(minHeight: Size.controlHeight)
            }
        }
        .multilineTextAlignment(.center)
        .frame(maxWidth: .infinity)
        .padding(.vertical, Spacing.lg)
    }

    private func message(_ text: String) -> some View {
        Text(text)
            .font(.typeBody)
            .foregroundStyle(Color.grimoire.muted)
            .multilineTextAlignment(.center)
            .padding(Padding.page)
    }
}

/// The Value, Copies, and Unique Cards tiles, side by side, or stacked at accessibility sizes.
private struct StatTiles: View {
    let model: CollectionModel

    @Environment(\.dynamicTypeSize) private var dynamicTypeSize

    var body: some View {
        let layout = dynamicTypeSize.isAccessibilitySize
            ? AnyLayout(VStackLayout(alignment: .leading, spacing: Spacing.md))
            : AnyLayout(HStackLayout(alignment: .top, spacing: Spacing.md))
        layout {
            tile("Value", model.valueText)
            tile("Copies", model.copiesText)
            tile("Unique Cards", model.uniqueCardsText)
        }
        .padding(.vertical, Spacing.xs)
    }

    private func tile(_ label: String, _ value: String) -> some View {
        VStack(alignment: .leading, spacing: Spacing.xxs) {
            Text(label)
                .font(.typeCaption)
                .foregroundStyle(Color.grimoire.muted)
            Text(value)
                .font(.typeStat)
                .foregroundStyle(Color.grimoire.textStrong)
                .minimumScaleFactor(0.6)
                .lineLimit(1)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .accessibilityElement(children: .combine)
    }
}

/// One removable chip per active filter.
private struct FilterChips: View {
    let model: CollectionModel

    var body: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: Spacing.sm) {
                if let finish = model.finishFilter {
                    chip(finish.label) { await model.setFinishFilter(nil) }
                }
                if let condition = model.conditionFilter {
                    chip(condition.label) { await model.setConditionFilter(nil) }
                }
                if model.priceFilter != .all {
                    chip(CollectionModel.priceLabel(model.priceFilter)) { await model.setPriceFilter(.all) }
                }
            }
        }
    }

    private func chip(_ label: String, remove: @escaping @MainActor () async -> Void) -> some View {
        Button {
            Task { await remove() }
        } label: {
            Label(label, systemImage: "xmark")
                .labelStyle(ChipLabelStyle())
                .font(.typeSmall)
                .padding(.horizontal, Spacing.md)
                .frame(minHeight: Size.controlHeight)
                .background(Color.grimoire.surfaceSunken, in: Capsule())
                .overlay(Capsule().strokeBorder(Color.grimoire.border))
        }
        .buttonStyle(.plain)
        .accessibilityLabel("Remove \(label)")
    }
}

/// A chip's text with its remove mark after it.
private struct ChipLabelStyle: LabelStyle {
    func makeBody(configuration: Configuration) -> some View {
        HStack(spacing: Spacing.xs) {
            configuration.title
            configuration.icon
                .imageScale(.small)
        }
    }
}

/// One group: name; `{SET} #{number} · {Finish} · {Condition}`; notes; the print problem; and,
/// trailing, `×{n}`, which VoiceOver reads as "{n} copies", and the estimate. At accessibility
/// sizes the trailing values stack below.
struct GroupRowView: View {
    let group: CollectionGroup

    @Environment(\.dynamicTypeSize) private var dynamicTypeSize

    var body: some View {
        let stacked = dynamicTypeSize.isAccessibilitySize
        let layout = stacked
            ? AnyLayout(VStackLayout(alignment: .leading, spacing: Spacing.xs))
            : AnyLayout(HStackLayout(alignment: .top, spacing: Spacing.md))
        layout {
            VStack(alignment: .leading, spacing: Spacing.xxs) {
                Text(group.name)
                    .font(.typeHeadline)
                    .foregroundStyle(Color.grimoire.textStrong)
                Text(CollectionModel.detailLine(group))
                    .font(.typeSmall)
                    .foregroundStyle(Color.grimoire.text)
                if let notes = group.notes {
                    Text(notes)
                        .font(.typeSmall)
                        .foregroundStyle(Color.grimoire.muted)
                }
                if let state = CollectionModel.printStateText(group) {
                    Text(state)
                        .font(.typeCaption)
                        .foregroundStyle(Color.grimoire.warningText)
                }
            }
            if !stacked { Spacer(minLength: 0) }
            VStack(alignment: stacked ? .leading : .trailing, spacing: Spacing.xxs) {
                Text("×\(countText(group.copyCount))")
                    .font(.typeHeadline.monospacedDigit())
                    .foregroundStyle(Color.grimoire.textStrong)
                    .accessibilityLabel(CollectionModel.copiesLabel(group.copyCount))
                Text(CollectionModel.valueText(group))
                    .font(.typeSmall.monospacedDigit())
                    .foregroundStyle(Color.grimoire.text)
            }
        }
        .padding(.vertical, Spacing.xxs)
        .frame(minHeight: Size.controlHeight)
        .accessibilityElement(children: .combine)
    }
}
