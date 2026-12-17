// Card detail (change add-ios-catalog-and-collection, Decisions 5, 6, 15, 16, and 19): the
// card's image, which opens the enlarged viewer; its text with mana symbols; the filled Add To
// Collection for the representative print; and every print with its prices, the owner's copies,
// Add One, and a context menu that opens Add To Collection for that print. Under the prints,
// one price date and, past 7 days, a warning. Leaving the screen dismisses its Add One toast.
// Each print row starts with the print's thumbnail and its set symbol (change
// add-ios-symbol-and-print-images, Decision 5); the rows sit in a lazy stack, so a thumbnail
// loads only when its row is built near the screen. The top image and each thumbnail open the
// one enlarged viewer.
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
                    text(card)
                    if model.canAdd, let representative = model.representativePrint {
                        Button {
                            addingPrint = representative
                        } label: {
                            Text(Self.addToCollection)
                                .frame(maxWidth: .infinity, minHeight: Size.controlHeight)
                        }
                        .buttonStyle(.borderedProminent)
                        .tint(Color.grimoire.accent)
                    }
                    prints
                } else if !model.loaded {
                    ProgressView()
                        .frame(maxWidth: .infinity)
                }
            }
            .padding(Padding.panel)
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
        .fullScreenCover(item: $viewedImage) { viewed in
            ImageViewer(url: viewed.url, name: viewed.title)
        }
    }

    private func image(_ card: CatalogCard) -> some View {
        Button {
            viewedImage = ViewedImage(url: model.representativePrint?.imageURL(.large), title: card.name)
        } label: {
            CardImageView(url: model.representativePrint?.imageURL(.normal), placeholderName: card.name)
                .frame(maxWidth: 360)
                .frame(maxWidth: .infinity)
        }
        .buttonStyle(.plain)
        .accessibilityLabel(card.name)
        .accessibilityAddTraits(.isImage)
        .accessibilityIdentifier("card image")
    }

    private func text(_ card: CatalogCard) -> some View {
        VStack(alignment: .leading, spacing: Spacing.md) {
            Text(card.name)
                .font(.typeHeading)
                .foregroundStyle(Color.grimoire.textStrong)
                .accessibilityAddTraits(.isHeader)
            let faces = model.faces
            ForEach(faces.indices, id: \.self) { index in
                let face = faces[index]
                VStack(alignment: .leading, spacing: Spacing.xs) {
                    if faces.count > 1 {
                        Text(face.name)
                            .font(.typeHeadline)
                            .foregroundStyle(Color.grimoire.textStrong)
                    }
                    if let manaCost = face.manaCost, !manaCost.trimmingCharacters(in: .whitespaces).isEmpty {
                        SymbolText(manaCost, table: model.symbolTable, textStyle: .body)
                            .font(.typeBody)
                    }
                    if let typeLine = face.typeLine, !typeLine.isEmpty {
                        Text(typeLine)
                            .font(.typeSmall)
                            .foregroundStyle(Color.grimoire.muted)
                    }
                    if let oracleText = face.oracleText {
                        SymbolText(oracleText, table: model.symbolTable, textStyle: .body)
                            .font(.typeBody)
                            .foregroundStyle(Color.grimoire.text)
                    }
                }
            }
            if let artist = model.representativePrint?.base.artist {
                Label(artist, systemImage: "paintbrush.pointed")
                    .font(.typeSmall)
                    .foregroundStyle(Color.grimoire.muted)
            }
        }
    }

    private var prints: some View {
        VStack(alignment: .leading, spacing: Spacing.md) {
            Text(Self.printsHeading)
                .font(.typeHeading)
                .foregroundStyle(Color.grimoire.textStrong)
                .accessibilityAddTraits(.isHeader)
            LazyVStack(alignment: .leading, spacing: Spacing.md) {
                ForEach(model.prints) { print in
                    PrintRowView(
                        print: print, model: model,
                        viewImage: {
                            viewedImage = ViewedImage(
                                url: print.imageURL(.large),
                                title: "\(model.card?.name ?? print.base.name), \(CardDetailModel.printTitle(print.base))")
                        },
                        addOne: model.canAdd ? {
                            Task {
                                await addOne.addOne(print)
                                await model.collectionChanged()
                            }
                        } : nil,
                        addToCollection: model.canAdd ? { addingPrint = print } : nil)
                    Divider()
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

/// One print: its thumbnail, then its set symbol and `{SET} #{number}`, its set name, release
/// date, prices, the Scryfall note, the owner's copies, and Add One. At accessibility sizes the
/// thumbnail sits above the text, and the copies and Add One stack below it.
struct PrintRowView: View {
    let print: EffectivePrint
    let model: CardDetailModel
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
            VStack(alignment: .leading, spacing: Spacing.xxs) {
                HStack(spacing: Spacing.xs) {
                    SetSymbol(setCode: print.base.setCode, table: model.symbolTable)
                    Text(title)
                        .font(.typeHeadline)
                        .foregroundStyle(Color.grimoire.textStrong)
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
            if !stacked { Spacer(minLength: 0) }
            VStack(alignment: stacked ? .leading : .trailing, spacing: Spacing.sm) {
                if let owned = model.ownedText(for: print.id) {
                    Text(owned)
                        .font(.typeSmall)
                        .foregroundStyle(Color.grimoire.text)
                }
                if let addOne {
                    Button("Add One", action: addOne)
                        .buttonStyle(.bordered)
                        .controlSize(.large)
                        .accessibilityLabel("Add One \(title)")
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .contentShape(Rectangle())
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("print \(title)")
        .contextMenu {
            if let addToCollection {
                Button(CardDetailView.addToCollection, action: addToCollection)
            }
        }
    }
}
