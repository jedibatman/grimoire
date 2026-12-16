// Edit Group and Edit Copy (change add-ios-catalog-and-collection, Decisions 13 and 19, and
// Global Constraints, "App Strings" and "Limits"): Printing (Choose Printing, searched by the
// stored name), Finish from the print's own, Condition, Notes of at most 255 code points, and,
// for a group, Copies from 1 to 5,000. A finish the print no longer offers is not preselected,
// and the form says why; a group with no print saves only with one chosen; a print this
// catalog lacks, or an unavailable catalog, keeps the finish as written. Save sends only what
// changed. A failed save keeps the form open with its toast inside the sheet, which covers the
// tab's own toast host.
import GrimoireCollection
import GrimoireData
import SwiftUI

struct EditGroupSheet: View {
    let appModel: AppModel
    let model: GroupDetailModel
    let group: CollectionGroup
    /// The copy Edit Copy edits; nil for Edit Group.
    let copyID: UUID?

    @Environment(\.dismiss) private var dismiss
    @State private var draft: EditDraft
    @State private var choosingPrint = false
    @State private var saving = false

    init(appModel: AppModel, model: GroupDetailModel, group: CollectionGroup, copyID: UUID?) {
        self.appModel = appModel
        self.model = model
        self.group = group
        self.copyID = copyID
        _draft = State(initialValue: EditDraft(group: group))
    }

    private var title: String { copyID == nil ? "Edit Group" : "Edit Copy" }

    /// The printing as the form shows it: the chosen or current print, or the group's state.
    private var printingText: String {
        if let print = draft.print { return "\(print.base.title) · \(print.base.setName)" }
        switch group.printState {
        case .noPrint: return "No Printing"
        case .notInCatalog: return "Print Not In This Catalog"
        default: return CollectionModel.printText(group) ?? ""
        }
    }

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    LabeledContent("Printing", value: printingText)
                    if draft.canChoosePrint {
                        Button(GroupDetailView.choosePrinting) { choosingPrint = true }
                            .frame(minHeight: Size.controlHeight)
                    }
                }
                Section {
                    Picker("Finish", selection: $draft.finish) {
                        if draft.finish == nil {
                            Text("").tag(Finish?.none)
                        }
                        ForEach(draft.finishOptions, id: \.self) { finish in
                            Text(finish.label).tag(Optional(finish))
                        }
                    }
                    .disabled(draft.finishOptions.count < 2 && draft.finish != nil)
                    if let notice = draft.finishNotice {
                        Text(notice)
                            .font(.typeSmall)
                            .foregroundStyle(Color.grimoire.warningText)
                    }
                    Picker("Condition", selection: $draft.condition) {
                        ForEach(Condition.allCases, id: \.self) { condition in
                            Text(condition.label).tag(condition)
                        }
                    }
                    TextField(
                        "Notes", text: Binding(get: { draft.notes }, set: { draft.notes = AddToCollectionSheet.capped($0) }),
                        axis: .vertical)
                    if copyID == nil {
                        Stepper(value: $draft.copies, in: EditDraft.copyRange) {
                            LabeledContent("Copies", value: countText(draft.copies))
                        }
                    }
                }
            }
            .safeAreaInset(edge: .bottom) { ToastHost(center: appModel.toasts) }
            .navigationTitle(title)
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Cancel") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("Save", action: save)
                        .buttonStyle(.borderedProminent)
                        .disabled(saving || !draft.canSave)
                }
            }
            .sheet(isPresented: $choosingPrint) {
                ChoosePrintingSheet(appModel: appModel, name: group.name) { print in draft.choose(print) }
            }
        }
    }

    private func save() {
        saving = true
        Task {
            let saved: Bool
            if let copyID {
                let changes = draft.copyChanges(from: group)
                saved = changes == CopyChanges() ? true : await model.saveCopy(copyID, changes)
            } else {
                let changes = draft.groupChanges(from: group)
                saved = changes == GroupChanges() ? true : await model.saveGroup(changes)
            }
            saving = false
            if saved { dismiss() }
        }
    }
}
