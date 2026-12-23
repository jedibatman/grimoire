// Card detail (change add-ios-catalog-and-collection, Decisions 5, 6, 15, 16, and 19): the
// card's image, which opens the enlarged viewer; its text with mana symbols; the filled Add To
// Collection; its legality; and every print with its prices, the owner's copies,
// Add, and a context menu that opens Add To Collection for that print. Under the prints,
// one price date and, past 7 days, a warning. Leaving the screen dismisses its Add toast.
// Each print row starts with the print's thumbnail and its set symbol (change
// add-ios-symbol-and-print-images, Decision 5); the rows sit in a lazy stack, so a thumbnail
// loads only when its row is built near the screen. The top image and each thumbnail open the
// one enlarged viewer. Tapping a print's text shows that print: the image, the artist, and Add
// To Collection switch to it, its row is marked, and the screen stays where it is (change
// improve-ios-card-detail, Decision 1).
import GrimoireData
import SwiftUI

struct CardDetailView: View {
    static let addToCollection = "Add To Collection"
    static let printsHeading = "Prints"

    private let appModel: AppModel
    @State private var model: CardDetailModel
    @State private var addOne: AddOneModel
    @State private var addingPrint: EffectivePrint?
    @State private var viewedImage: ViewedImage?
    @State private var position = ScrollPosition()
    @State private var hold = RowHold()

    init(appModel: AppModel, route: CardRoute) {
        self.appModel = appModel
        _model = State(initialValue: CardDetailModel(
            appModel: appModel, oracleID: route.oracleID, representativePrintID: route.representativePrintID,
            source: route.source))
        _addOne = State(initialValue: AddOneModel(appModel: appModel))
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: Spacing.xl) {
                if model.failed {
                    Text(SettingsView.catalogProblem)
                        .font(.typeBody)
                        .foregroundStyle(Color.grimoire.muted)
                } else if let card = model.card {
                    image(card)
                    CardTextSection(
                        card: card, faces: model.faces, table: model.symbolTable, artist: model.shownPrint?.base.artist)
                    if model.canAdd, let shown = model.shownPrint {
                        Button {
                            addingPrint = shown
                        } label: {
                            Text(Self.addToCollection)
                                .frame(maxWidth: .infinity, minHeight: Size.controlHeight)
                        }
                        .buttonStyle(.borderedProminent)
                        .tint(Color.grimoire.accent)
                    }
                    if let legality = model.legality {
                        CardLegalityView(section: legality)
                    }
                    prints
                } else if !model.loaded {
                    ProgressView()
                        .frame(maxWidth: .infinity)
                }
            }
            .padding(Padding.panel)
            .coordinateSpace(.named(RowHold.space))
        }
        .scrollPosition($position)
        .onScrollGeometryChange(for: CGFloat.self) { $0.contentOffset.y + $0.contentInsets.top } action: { _, y in
            hold.scrolled = y
        }
        .onScrollPhaseChange { _, phase in
            if phase == .tracking || phase == .interacting { hold.release() }
        }
        .background(Color.grimoire.bg)
        .navigationTitle(model.card?.name ?? "")
        .navigationBarTitleDisplayMode(.inline)
        .task { await model.open() }
        .task { await model.observeChanges() }
        .onDisappear { appModel.toasts.dismiss(key: AddOneModel.toastKey) }
        .sheet(item: $addingPrint) { print in
            AddToCollectionSheet(model: model, print: print, toasts: appModel.toasts)
        }
        .imageViewer(item: $viewedImage)
    }

    private func image(_ card: CatalogCard) -> some View {
        Button {
            viewedImage = ViewedImage(url: model.shownPrint?.imageURL(.large), title: card.name)
        } label: {
            CardImageView(url: model.shownPrint?.imageURL(.normal), placeholderName: card.name)
                .frame(maxWidth: 360)
                .frame(maxWidth: .infinity)
        }
        .buttonStyle(.plain)
        .accessibilityLabel(card.name)
        .accessibilityAddTraits(.isImage)
        .accessibilityIdentifier("card image")
    }

    /// Shows `print` at the top. VoiceOver says so after the tapped row's own speech; its focus
    /// stays on the row.
    private func show(_ print: EffectivePrint) {
        guard !model.isShown(print) else { return }
        hold.hold(print.id)
        model.show(print)
        UIAccessibility.post(
            notification: .announcement,
            argument: NSAttributedString(
                string: CardDetailModel.showingAnnouncement(print.base),
                attributes: [.accessibilitySpeechQueueAnnouncement: true]))
    }

    private var prints: some View {
        // Read once: a basic land has over 900 prints.
        let shownID = model.shownPrint?.id
        let shown = model.prints.firstIndex { $0.id == shownID }
        return VStack(alignment: .leading, spacing: Spacing.md) {
            Text(Self.printsHeading)
                .font(.typeHeading)
                .foregroundStyle(Color.grimoire.textStrong)
                .accessibilityAddTraits(.isHeader)
            LazyVStack(alignment: .leading, spacing: Spacing.md) {
                ForEach(Array(model.prints.enumerated()), id: \.element.id) { index, print in
                    PrintRowView(
                        print: print, model: model, isShown: index == shown,
                        onShow: { show(print) },
                        viewImage: {
                            viewedImage = .print(print, cardName: model.card?.name ?? print.base.name)
                        },
                        addOne: model.canAdd ? {
                            Task {
                                await addOne.addOne(print)
                                await model.collectionChanged()
                            }
                        } : nil,
                        addToCollection: model.canAdd ? { addingPrint = print } : nil)
                    .onGeometryChange(for: CGFloat.self) {
                        $0.frame(in: .named(RowHold.space)).minY
                    } action: { top in
                        if let y = hold.moved(print.id, to: top) { position.scrollTo(y: y) }
                    }
                    // The shown row's border stands alone.
                    Divider()
                        .opacity(index == shown || index + 1 == shown ? 0 : 1)
                }
            }
            if let date = model.priceDateText {
                Text(date)
                    .font(.typeSmall)
                    .foregroundStyle(Color.grimoire.muted)
            }
            if let warning = model.priceWarning {
                Label(warning, systemImage: "exclamationmark.triangle")
                    .font(.typeSmall)
                    .foregroundStyle(Color.grimoire.warningText)
            }
        }
    }
}

/// Keeps the row just tapped where it is on the screen. Showing its print can change the height of
/// what is above it: another row loses its Shown tag's line, or the artist's name wraps. The
/// screen then scrolls by as much. The hold ends when the reader scrolls, or once the tap's
/// changes have settled, so nothing later moves the screen.
@MainActor
final class RowHold {
    static let space = "card detail"
    private static let settling = Duration.milliseconds(500)

    /// How far the content is scrolled from its top.
    var scrolled: CGFloat = 0
    /// Each built row's top in the content.
    private var tops: [UUID: CGFloat] = [:]
    /// The held row and its top below the screen's.
    private var held: (id: UUID, place: CGFloat)?
    private var ending: Task<Void, Never>?

    func hold(_ id: UUID) {
        held = tops[id].map { (id, $0 - scrolled) }
        ending?.cancel()
        ending = Task {
            try? await Task.sleep(for: Self.settling)
            if !Task.isCancelled { held = nil }
        }
    }

    func release() {
        ending?.cancel()
        held = nil
    }

    /// Notes a row's new top; answers where to scroll when it is the held row that moved.
    func moved(_ id: UUID, to top: CGFloat) -> CGFloat? {
        let before = tops.updateValue(top, forKey: id)
        guard let held, held.id == id, top != before else { return nil }
        return top - held.place
    }
}

/// One print: its thumbnail, then its set symbol and `{SET} #{number}`, its set name, release
/// date, prices, the Scryfall note, the owner's copies, and Add. At accessibility sizes the
/// thumbnail sits above the text, and the copies and Add stack below it. The text is a button
/// that shows the print at the top of the screen; the shown print's row is bordered and tagged.
struct PrintRowView: View {
    let print: EffectivePrint
    let model: CardDetailModel
    let isShown: Bool
    let onShow: () -> Void
    /// Opens the enlarged viewer on this print's `large` image.
    let viewImage: () -> Void
    let addOne: (() -> Void)?
    let addToCollection: (() -> Void)?

    @Environment(\.dynamicTypeSize) private var dynamicTypeSize

    var body: some View {
        let stacked = dynamicTypeSize.isAccessibilitySize
        let layout = stacked
            ? AnyLayout(VStackLayout(alignment: .leading, spacing: Spacing.sm))
            : AnyLayout(HStackLayout(alignment: .top, spacing: Spacing.md))
        let title = CardDetailModel.printTitle(print.base)
        layout {
            PrintThumbnail(print: print, title: title, onTap: viewImage)
            Button(action: onShow) {
                details(title: title, stacked: stacked)
                    // The button's own fade would slide the text when the tag's line comes or goes.
                    .animation(nil, value: isShown)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityHint("Shows this print above.")
            .accessibilityAddTraits(isShown ? .isSelected : [])
            .accessibilityIdentifier("show \(title)")
            VStack(alignment: stacked ? .leading : .trailing, spacing: Spacing.sm) {
                if let owned = model.ownedText(for: print.id) {
                    Text(owned)
                        .font(.typeSmall)
                        .foregroundStyle(Color.grimoire.text)
                }
                if let addOne {
                    Button("Add", action: addOne)
                        .buttonStyle(.bordered)
                        .controlSize(.large)
                        .accessibilityLabel("Add \(title)")
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(Spacing.xs)
        .background {
            if isShown {
                RoundedRectangle(cornerRadius: Radius.md)
                    .fill(Color.grimoire.surfaceRaised)
                    .strokeBorder(Color.grimoire.accent)
            }
        }
        .contentShape(Rectangle())
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("print \(title)")
        .contextMenu {
            if let addToCollection {
                Button(CardDetailView.addToCollection, action: addToCollection)
            }
        }
    }

    private func details(title: String, stacked: Bool) -> some View {
        VStack(alignment: .leading, spacing: Spacing.xxs) {
            // Beside the title, the tag keeps its place while hidden, so marking a row moves nothing.
            // Below a long title, or at accessibility sizes, that would leave a gap in every such
            // row, so there it comes and goes.
            ViewThatFits(in: .horizontal) {
                HStack(spacing: Spacing.xs) {
                    titleLine(title)
                    if isShown || !stacked { shownTag }
                }
                VStack(alignment: .leading, spacing: Spacing.xxs) {
                    titleLine(title)
                    if isShown { shownTag }
                }
            }
            Text(print.base.setName)
                .font(.typeSmall)
                .foregroundStyle(Color.grimoire.text)
            if let released = model.releaseDateText(print.base) {
                Text(released)
                    .font(.typeCaption)
                    .foregroundStyle(Color.grimoire.muted)
            }
            let lines = CardDetailModel.priceLines(print)
            if lines.isEmpty {
                Text(CardDetailModel.noPrice)
                    .font(.typeSmall)
                    .foregroundStyle(Color.grimoire.muted)
            } else {
                ForEach(lines, id: \.label) { line in
                    Text("\(line.label) \(line.value)")
                        .font(.typeSmall.monospacedDigit())
                        .foregroundStyle(Color.grimoire.text)
                }
            }
            if let note = CardDetailModel.missingNote(print) {
                Text(note)
                    .font(.typeCaption)
                    .foregroundStyle(Color.grimoire.warningText)
            }
        }
    }

    private func titleLine(_ title: String) -> some View {
        HStack(spacing: Spacing.xs) {
            SetSymbol(setCode: print.base.setCode, table: model.symbolTable, rarity: print.base.rarity)
            Text(title)
                .font(.typeHeadline)
                .foregroundStyle(Color.grimoire.textStrong)
        }
    }

    private var shownTag: some View {
        Text(CardDetailModel.shownTag)
            .font(.typeCaption.weight(.semibold))
            .textCase(.uppercase)
            .foregroundStyle(Color.grimoire.muted)
            .padding(.vertical, Spacing.hair)
            .padding(.horizontal, Spacing.xs)
            .overlay(RoundedRectangle(cornerRadius: Radius.xs).strokeBorder(Color.grimoire.controlBorder))
            .fixedSize()
            .opacity(isShown ? 1 : 0)
            .accessibilityLabel(CardDetailModel.shownTag)
            .accessibilityHidden(!isShown)
    }
}
