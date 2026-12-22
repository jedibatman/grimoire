// The Quick Add sheet, titled Add Cards (change add-ios-catalog-and-collection, Decisions 16
// and 19; its labels are change shorten-ios-add-labels, Decision 1), driven by QuickAddModel:
// the Card Name field, which keeps focus and selects its text after each add; the status line;
// Add (filled), Other Prints, and Full Form for the active option; the options, a tap making
// one active; Added This Visit, newest first, with Undo per row; and the Finish, Condition,
// and Set settings, last, so the field and its options stay above the keyboard while the
// reader adds card after card. A successful add raises no toast. Full Form opens the Add To
// Collection form for the print, whose own toast shows here. The list keeps its place when iOS
// announces its keyboard again, as on the first tap after typing on a hardware keyboard (change
// keep-add-cards-list-in-place, Decision 1).
import GrimoireData
import SwiftUI
import UIKit

struct QuickAddSheet: View {
    /// The Add To Collection form Full Form opens.
    private struct FullForm: Identifiable {
        let id = UUID()
        let model: CardDetailModel
        let print: EffectivePrint
    }

    /// The Card Name field as UIKit draws it, so it can stop observing the keyboard. A class,
    /// so that storing the field does not redraw the view.
    private final class CardNameField {
        weak var field: UITextField?

        /// A focused UITextField answers UIKit's "keyboard did show" by scrolling its list back
        /// to itself, and does nothing else with it. UIKit posts it when a tap follows typing on
        /// a hardware keyboard, so a tap on Undo would lose the reader's place. Removing an
        /// observer that is not there does nothing.
        func stopObservingKeyboard() {
            guard let field else { return }
            NotificationCenter.default.removeObserver(
                field, name: UIResponder.keyboardDidShowNotification, object: nil)
        }
    }

    private let appModel: AppModel
    @State private var cardNameField = CardNameField()
    @State private var model: QuickAddModel
    @State private var selection: TextSelection?
    @State private var fullForm: FullForm?
    @FocusState private var fieldFocused: Bool
    @Environment(\.dismiss) private var dismiss

    init(appModel: AppModel) {
        self.appModel = appModel
        _model = State(initialValue: QuickAddModel(appModel: appModel))
    }

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    TextField(
                        QuickAddModel.fieldLabel, text: Binding(get: { model.text }, set: { model.updateText($0) }),
                        selection: $selection)
                        .focused($fieldFocused)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                        .submitLabel(.return)
                        .onSubmit {
                            model.submit()
                            fieldFocused = true
                        }
                        .frame(minHeight: Size.controlHeight)
                    if let message = model.statusText {
                        Text(message)
                            .font(.typeSmall)
                            .foregroundStyle(Color.grimoire.warningText)
                    }
                    actions
                }
                if !model.options.isEmpty {
                    Section {
                        ForEach(model.options) { option in
                            optionRow(option)
                        }
                    }
                }
                if let other = model.otherPrints {
                    otherPrints(other)
                }
                if !model.log.isEmpty {
                    Section(QuickAddModel.logHeading) {
                        ForEach(model.log) { row in
                            logRow(row)
                        }
                    }
                }
                settings
            }
            .safeAreaInset(edge: .bottom) { ToastHost(center: appModel.toasts) }
            .navigationTitle(QuickAddModel.title)
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("Done") { dismiss() }
                }
            }
            .onChange(of: model.selectionRequests) {
                let text = model.text
                selection = TextSelection(range: text.startIndex..<text.endIndex)
                fieldFocused = true
            }
            // UIKit adds the observer each time the field becomes first responder. It is removed
            // at two moments, because neither is enough alone:
            // - When the field begins editing. UIKit adds the observer just after this
            //   notification, in the same call, so the removal waits for a task. This covers a
            //   field that regains focus partway through a scroll, as after the Set picker.
            // - When the list scrolls. An Other Prints Add makes the focused field first
            //   responder again without "did begin editing". The list's offset then changes again:
            //   UIKit scrolls it to the field, or a new status line moves it.
            // The placeholder check leaves the Full Form's fields alone.
            .onReceive(NotificationCenter.default.publisher(for: UITextField.textDidBeginEditingNotification)) { note in
                guard let field = note.object as? UITextField, field.placeholder == QuickAddModel.fieldLabel else { return }
                cardNameField.field = field
                Task { cardNameField.stopObservingKeyboard() }
            }
            .onScrollGeometryChange(for: CGFloat.self) { $0.contentOffset.y } action: { _, _ in
                cardNameField.stopObservingKeyboard()
            }
            .task { await model.loadSetOptions() }
            .task { await model.observeChanges() }
            .onAppear { fieldFocused = true }
            .sheet(item: $fullForm) { form in
                AddToCollectionSheet(model: form.model, print: form.print, toasts: appModel.toasts)
            }
        }
    }

    private var settings: some View {
        Section {
            Picker("Finish", selection: Binding(get: { model.settings.foil }, set: { model.setFoil($0) })) {
                Text("Print Default").tag(false)
                Text("Foil").tag(true)
            }
            Picker("Condition", selection: Binding(get: { model.settings.condition }, set: { model.setCondition($0) })) {
                ForEach(Condition.allCases, id: \.self) { condition in
                    Text(condition.label).tag(condition)
                }
            }
            Picker("Set", selection: Binding(get: { model.settings.setCode }, set: { model.setSetCode($0) })) {
                Text("Any Set").tag(String?.none)
                ForEach(model.setOptions) { set in
                    Text("\(set.name) (\(TextCase.upper(set.code)))").tag(Optional(set.code))
                }
            }
            .pickerStyle(.navigationLink)
        }
    }

    private func optionRow(_ option: QuickAddModel.Option) -> some View {
        let active = option == model.activeOption
        return Button {
            model.choose(option)
            fieldFocused = true
        } label: {
            HStack(alignment: .top, spacing: Spacing.md) {
                Image(systemName: active ? "checkmark.circle.fill" : "circle")
                    .foregroundStyle(active ? Color.grimoire.accent : Color.grimoire.muted)
                    .accessibilityHidden(true)
                VStack(alignment: .leading, spacing: Spacing.xxs) {
                    Text(option.title)
                        .font(.typeHeadline)
                        .foregroundStyle(Color.grimoire.textStrong)
                    let details = [option.printCountText, model.ownedText(for: option)].compactMap(\.self)
                    if !details.isEmpty {
                        Text(details.joined(separator: " · "))
                            .font(.typeSmall)
                            .foregroundStyle(Color.grimoire.text)
                    }
                }
                Spacer(minLength: 0)
            }
            .frame(minHeight: Size.controlHeight)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityElement(children: .combine)
        .accessibilityAddTraits(active ? .isSelected : [])
    }

    private var actions: some View {
        ViewThatFits(in: .horizontal) {
            HStack(spacing: Spacing.sm) { actionButtons }
            VStack(alignment: .leading, spacing: Spacing.sm) { actionButtons }
        }
    }

    @ViewBuilder
    private var actionButtons: some View {
        Button {
            model.submit()
            fieldFocused = true
        } label: {
            Text(QuickAddModel.addLabel).frame(minHeight: Size.controlHeight)
        }
        .buttonStyle(.borderedProminent)
        .tint(Color.grimoire.accent)
        .disabled(model.text.trimmingCharacters(in: .whitespaces).unicodeScalars.count < QuickAddModel.minLength)
        Button {
            Task { await model.showOtherPrints() }
        } label: {
            Text("Other Prints").frame(minHeight: Size.controlHeight)
        }
        .buttonStyle(.bordered)
        .disabled(model.activeOption == nil)
        Button {
            guard let option = model.activeOption else { return }
            fullForm = FullForm(
                model: CardDetailModel(
                    appModel: appModel, oracleID: option.oracleID, representativePrintID: option.print.id, source: .quickAdd),
                print: option.print)
        } label: {
            Text("Full Form").frame(minHeight: Size.controlHeight)
        }
        .buttonStyle(.bordered)
        .disabled(model.activeOption == nil)
    }

    private func otherPrints(_ other: QuickAddModel.OtherPrints) -> some View {
        Section {
            ForEach(other.prints) { print in
                HStack(spacing: Spacing.md) {
                    VStack(alignment: .leading, spacing: Spacing.xxs) {
                        Text(print.base.title)
                            .font(.typeHeadline)
                            .foregroundStyle(Color.grimoire.textStrong)
                        Text(print.base.setName)
                            .font(.typeSmall)
                            .foregroundStyle(Color.grimoire.text)
                    }
                    Spacer(minLength: 0)
                    Button("Add") {
                        model.add(print, oracleID: other.option.oracleID)
                        fieldFocused = true
                    }
                    .buttonStyle(.bordered)
                    .controlSize(.large)
                    .accessibilityLabel("Add \(print.base.title)")
                }
                .frame(minHeight: Size.controlHeight)
            }
        } header: {
            HStack {
                Text("Other Prints")
                Spacer()
                Button {
                    model.closeOtherPrints()
                } label: {
                    Text("Done")
                        .frame(minWidth: Size.controlHeight, minHeight: Size.controlHeight)
                        .contentShape(Rectangle())
                }
                .textCase(nil)
            }
        }
    }

    private func logRow(_ row: QuickAddModel.LogRow) -> some View {
        HStack(alignment: .top, spacing: Spacing.md) {
            VStack(alignment: .leading, spacing: Spacing.xxs) {
                Text(row.title)
                    .font(.typeSmall)
                    .foregroundStyle(Color.grimoire.textStrong)
                Text(row.resultText ?? row.ownedText)
                    .font(.typeCaption)
                    .foregroundStyle(Color.grimoire.muted)
            }
            Spacer(minLength: 0)
            if row.canUndo || row.state == .undoing {
                Button("Undo") { Task { await model.undo(row.id) } }
                    .buttonStyle(.bordered)
                    .controlSize(.large)
                    .disabled(!row.canUndo)
                    .accessibilityLabel("Undo \(row.print.name) \(row.print.title)")
            }
        }
        .frame(minHeight: Size.controlHeight)
    }
}
