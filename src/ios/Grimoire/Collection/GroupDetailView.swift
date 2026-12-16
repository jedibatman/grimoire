// Group detail (change add-ios-catalog-and-collection, Decisions 6, 13, 14, 16, and 19, and
// Global Constraints, "App Strings"): the print's `normal` image beside the group's name, which
// opens the enlarged viewer, when the group's print is in this catalog; the print line and
// notes; Copies, Unit Price, Estimated Value, and Prices As Of; Edit Group (filled), Add One
// More (hidden where an add would be refused), Card Details, and Delete Group with its
// confirmation; and each copy with its added date and swipe actions Edit Copy and Delete Copy,
// named with the card. A group whose print this catalog lacks offers Choose Printing; one with
// no print must choose one, so there Choose Printing is the filled action, and its sheet stays
// open until the save answers. A read that fails shows the collection's error with Try Again.
// Leaving the screen dismisses its Add One More toast.
import GrimoireCollection
import GrimoireData
import SwiftUI

struct GroupDetailView: View {
    /// What the edit sheet edits.
    private enum Editing: Identifiable {
        case group
        case copy(Copy)

        var id: String {
            switch self {
            case .group: "group"
            case let .copy(copy): copy.id.uuidString
            }
        }
    }

    static let notInCatalog = "This printing isn't in this catalog. Choose its printing to price it again."
    static let noPrinting = "This copy has no printing. Choose its printing to price it."
    static let choosePrinting = "Choose Printing"

    private let appModel: AppModel
    @State private var model: GroupDetailModel
    @State private var editing: Editing?
    @State private var choosingPrint = false
    @State private var showingDetails = false
    @State private var viewingImage = false
    @Environment(\.dismiss) private var dismiss

    init(appModel: AppModel, route: GroupRoute) {
        self.appModel = appModel
        _model = State(initialValue: GroupDetailModel(appModel: appModel, copyID: route.copyID))
    }

    var body: some View {
        Group {
            if model.errorDetails != nil {
                failure
            } else if let group = model.group {
                detail(group)
            } else if !model.loaded {
                ProgressView()
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Color.grimoire.bg)
        .navigationTitle(model.group?.name ?? "")
        .navigationBarTitleDisplayMode(.inline)
        .task { await model.open() }
        .task { await model.observeChanges() }
        .onChange(of: model.gone) { _, gone in
            if gone { dismiss() }
        }
        .onDisappear { appModel.toasts.dismiss(key: GroupDetailModel.toastKey) }
        .alert(
            model.deleteTitle ?? "",
            isPresented: Binding(get: { model.pendingDelete != nil }, set: { if !$0 { model.cancelDelete() } }),
            presenting: model.pendingDelete
        ) { pending in
            // The alert clears its binding before this runs, so the delete travels with it.
            Button("Delete", role: .destructive) { Task { await model.confirmDelete(pending) } }
            Button("Cancel", role: .cancel) { model.cancelDelete() }
        } message: { _ in
            Text(model.deleteMessage ?? "")
        }
        .sheet(item: $editing) { target in
            if let group = model.group {
                switch target {
                case .group:
                    EditGroupSheet(appModel: appModel, model: model, group: group, copyID: nil)
                case let .copy(copy):
                    EditGroupSheet(appModel: appModel, model: model, group: group, copyID: copy.id)
                }
            }
        }
        .fullScreenCover(isPresented: $viewingImage) {
            ImageViewer(url: model.group?.print?.imageURL(.large), name: model.group?.name ?? "")
        }
        .sheet(isPresented: $choosingPrint) {
            if let group = model.group {
                ChoosePrintingSheet(appModel: appModel, name: group.name) { print in
                    await model.choosePrinting(print.id)
                }
            }
        }
    }

    /// A read that failed: the collection's error, with Try Again and Details.
    private var failure: some View {
        ContentUnavailableView {
            Label(CollectionModel.errorTitle, systemImage: "exclamationmark.triangle")
        } actions: {
            Button("Try Again") { Task { await model.load() } }
                .buttonStyle(.borderedProminent)
                .tint(Color.grimoire.accent)
            Button("Details") { showingDetails = true }
        }
        .alert(CollectionModel.errorTitle, isPresented: $showingDetails) {
            Button("OK", role: .cancel) {}
        } message: {
            Text(model.errorDetails ?? "")
        }
    }

    /// The print problem's banner owns the screen's filled action.
    private func bannerText(_ group: CollectionGroup) -> String? {
        switch group.printState {
        case .notInCatalog: Self.notInCatalog
        case .noPrint: Self.noPrinting
        default: nil
        }
    }

    private func detail(_ group: CollectionGroup) -> some View {
        let banner = bannerText(group)
        return List {
            Section {
                HStack(alignment: .top, spacing: Spacing.md) {
                    if let print = group.print {
                        Button {
                            viewingImage = true
                        } label: {
                            CardImageView(url: print.imageURL(.normal), placeholderName: group.name)
                                .frame(width: 96)
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel(group.name)
                        .accessibilityAddTraits(.isImage)
                        .accessibilityIdentifier("card image")
                    }
                    VStack(alignment: .leading, spacing: Spacing.xxs) {
                        Text(group.name)
                            .font(.typeHeading)
                            .foregroundStyle(Color.grimoire.textStrong)
                            .accessibilityAddTraits(.isHeader)
                        Text(CollectionModel.detailLine(group))
                            .font(.typeSmall)
                            .foregroundStyle(Color.grimoire.text)
                        if let notes = group.notes {
                            Text(notes)
                                .font(.typeSmall)
                                .foregroundStyle(Color.grimoire.muted)
                        }
                    }
                }
                if let banner {
                    VStack(alignment: .leading, spacing: Spacing.sm) {
                        Text(banner)
                            .font(.typeSmall)
                            .foregroundStyle(Color.grimoire.warningText)
                        filledButton(Self.choosePrinting) { choosingPrint = true }
                    }
                }
                if group.printState == .catalogUnavailable {
                    Label(SettingsView.catalogProblem, systemImage: "exclamationmark.triangle")
                        .font(.typeSmall)
                        .foregroundStyle(Color.grimoire.warningText)
                }
            }
            Section {
                LabeledContent("Copies", value: countText(group.copyCount))
                LabeledContent("Unit Price", value: group.valuation.unitPriceUSD.map(USDFormat.string) ?? CardDetailModel.noPrice)
                LabeledContent("Estimated Value", value: CollectionModel.valueText(group))
                if let print = group.print {
                    LabeledContent("Prices As Of", value: GroupDetailModel.dateText(print.pricesAsOf))
                }
            }
            .font(.typeBody.monospacedDigit())
            Section {
                if banner == nil {
                    filledButton("Edit Group") { editing = .group }
                } else {
                    Button("Edit Group") { editing = .group }
                        .frame(minHeight: Size.controlHeight)
                }
                if model.canAddOneMore {
                    Button("Add One More") { Task { await model.addOneMore() } }
                        .frame(minHeight: Size.controlHeight)
                }
                if let print = group.print {
                    NavigationLink("Card Details", value: CardRoute(
                        oracleID: print.base.oracleID, representativePrintID: print.id, source: .collection))
                }
                Button("Delete Group", role: .destructive) { model.requestDeleteGroup() }
                    .frame(minHeight: Size.controlHeight)
            }
            Section("Copies") {
                ForEach(group.copies) { copy in
                    Text(GroupDetailModel.addedText(copy))
                        .font(.typeBody)
                        .foregroundStyle(Color.grimoire.text)
                        .frame(maxWidth: .infinity, minHeight: Size.controlHeight, alignment: .leading)
                        .swipeActions(edge: .trailing) {
                            Button("Delete Copy", role: .destructive) { model.requestDeleteCopy(copy.id) }
                                .accessibilityLabel("Delete Copy Of \(group.name)")
                            Button("Edit Copy") { editing = .copy(copy) }
                                .accessibilityLabel("Edit Copy Of \(group.name)")
                        }
                }
            }
        }
        .scrollContentBackground(.hidden)
    }

    private func filledButton(_ title: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(title)
                .frame(maxWidth: .infinity, minHeight: Size.controlHeight)
        }
        .buttonStyle(.borderedProminent)
        .tint(Color.grimoire.accent)
    }
}
