// Choose Printing (change add-ios-catalog-and-collection, Decisions 13 and 19): the catalog
// searched by the group's stored name, which the reader may change, listing the prints of the
// best-matching cards with their set, release date, and finishes. Choosing a print hands it
// back, and the sheet closes once the caller answers that it took it: group detail saves at
// once and answers false when the save fails, keeping the sheet open over the failure's toast;
// the edit form fills its draft. Each row is two sibling buttons (change
// add-ios-symbol-and-print-images, Decision 5): the print's thumbnail, which opens the enlarged
// viewer, and the rest of the row, its set symbol and text, which chooses the print. The second
// fills the row beside the thumbnail, edge to edge, so a tap anywhere outside the thumbnail
// chooses; at accessibility text sizes the thumbnail sits above it, as in card detail.
import GrimoireData
import SwiftUI

struct ChoosePrintingSheet: View {
    /// The most cards whose prints the sheet lists.
    static let cardLimit = 5

    private struct CardPrints: Identifiable {
        var id: UUID { oracleID }
        let oracleID: UUID
        let name: String
        let prints: [EffectivePrint]
    }

    let appModel: AppModel
    /// Answers whether the print was taken; the sheet closes only then.
    let onChoose: (EffectivePrint) async -> Bool

    @Environment(\.dismiss) private var dismiss
    @State private var text: String
    @State private var cards: [CardPrints] = []
    @State private var searched = false
    @State private var saving = false
    @State private var symbolTable: CatalogSymbolTable = .empty
    @State private var viewedImage: ViewedImage?
    @Environment(\.dynamicTypeSize) private var dynamicTypeSize

    init(appModel: AppModel, name: String, onChoose: @escaping (EffectivePrint) async -> Bool) {
        self.appModel = appModel
        self.onChoose = onChoose
        _text = State(initialValue: name)
    }

    var body: some View {
        NavigationStack {
            List {
                ForEach(cards) { card in
                    Section(card.name) {
                        ForEach(card.prints) { print in
                            printRow(print, cardName: card.name)
                        }
                    }
                }
            }
            .overlay {
                if searched, cards.isEmpty {
                    ContentUnavailableView {
                        Label(CatalogSearchModel.noResultsTitle, systemImage: "magnifyingglass")
                    }
                }
            }
            .safeAreaInset(edge: .bottom) { ToastHost(center: appModel.toasts) }
            .searchable(text: $text, placement: .navigationBarDrawer(displayMode: .always), prompt: CatalogSearchView.prompt)
            .navigationTitle(GroupDetailView.choosePrinting)
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Cancel") { dismiss() }
                }
            }
            .fullScreenCover(item: $viewedImage) { viewed in
                ImageViewer(url: viewed.url, name: viewed.title)
            }
            .task {
                if let catalogSearch = appModel.catalogSearch {
                    symbolTable = (try? await catalogSearch.symbolTable()) ?? .empty
                }
            }
            .task(id: text) {
                // The stored name searches at once; a change settles first.
                if searched {
                    do { try await Task.sleep(for: .milliseconds(300)) } catch { return }
                }
                await search(text)
            }
        }
    }

    private func choose(_ print: EffectivePrint) {
        saving = true
        Task {
            let taken = await onChoose(print)
            saving = false
            if taken { dismiss() }
        }
    }

    /// The thumbnail and the choosing text side by side, or stacked at accessibility sizes. The
    /// row has no insets of its own but the leading one: the padding sits inside the choosing
    /// button, so the whole row outside the thumbnail chooses.
    private func printRow(_ print: EffectivePrint, cardName: String) -> some View {
        let stacked = dynamicTypeSize.isAccessibilitySize
        let layout = stacked
            ? AnyLayout(VStackLayout(alignment: .leading, spacing: 0))
            : AnyLayout(HStackLayout(alignment: .top, spacing: 0))
        return layout {
            PrintThumbnail(print: print, title: CardDetailModel.printTitle(print.base)) {
                viewedImage = ViewedImage(
                    url: print.imageURL(.large),
                    title: "\(cardName), \(CardDetailModel.printTitle(print.base))")
            }
            .padding(stacked ? .top : .vertical, Spacing.sm)
            Button {
                choose(print)
            } label: {
                row(print)
                    .padding(.leading, stacked ? 0 : Spacing.md)
                    .padding(.trailing, Spacing.lg)
                    .padding(.vertical, Spacing.sm)
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.borderless)
        }
        // The text's button takes the row's full height beside a taller thumbnail.
        .fixedSize(horizontal: false, vertical: true)
        .listRowInsets(EdgeInsets(top: 0, leading: Spacing.lg, bottom: 0, trailing: 0))
        // Both buttons wait out a save, so no viewer opens under the sheet's dismissal.
        .disabled(saving)
    }

    private func row(_ print: EffectivePrint) -> some View {
        VStack(alignment: .leading, spacing: Spacing.xxs) {
            HStack(spacing: Spacing.xs) {
                SetSymbol(setCode: print.base.setCode, table: symbolTable)
                Text(CardDetailModel.printTitle(print.base))
                    .font(.typeHeadline)
                    .foregroundStyle(Color.grimoire.textStrong)
            }
            Text(print.base.setName)
                .font(.typeSmall)
                .foregroundStyle(Color.grimoire.text)
            Text(([Self.releaseText(print.base)].compactMap(\.self) + [print.availableFinishes.map(\.label).joined(separator: ", ")])
                .filter { !$0.isEmpty }.joined(separator: " · "))
                .font(.typeCaption)
                .foregroundStyle(Color.grimoire.muted)
        }
        .frame(maxWidth: .infinity, minHeight: Size.controlHeight, alignment: .leading)
        .contentShape(Rectangle())
        .accessibilityElement(children: .combine)
    }

    /// The release date in the medium style of en-US (`Jul 16, 2010`); nil without one.
    private static func releaseText(_ print: CatalogPrint) -> String? {
        guard let text = print.releasedAt, let date = try? Date("\(text)T00:00:00Z", strategy: .iso8601) else { return nil }
        return date.formatted(CardDetailModel.dateStyle(timeZone: TimeZone(identifier: "UTC")!))
    }

    private func search(_ text: String) async {
        defer { searched = true }
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.unicodeScalars.count >= CatalogSearchModel.minLength,
              let catalogSearch = appModel.catalogSearch, let effective = appModel.effectiveCatalog,
              let page = try? await catalogSearch.search(text: trimmed, filters: CatalogSearchFilters(), limit: Self.cardLimit)
        else {
            cards = []
            return
        }
        var found: [CardPrints] = []
        for row in page.rows {
            guard let prints = try? await effective.prints(oracleID: row.oracleID), !prints.isEmpty else { continue }
            found.append(CardPrints(oracleID: row.oracleID, name: row.name, prints: prints))
        }
        guard !Task.isCancelled else { return }
        cards = found
    }
}
