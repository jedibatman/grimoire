// The full Add To Collection form (change add-ios-catalog-and-collection, Decisions 16 and 19),
// locked to one print as the web's add-print dialog is: the print's finishes only (any concrete
// finish when it declares none), a condition, notes of at most 255 code points, and 1 to 5,000
// copies. Saving raises a toast without Undo, as the web's form offers none. A failed save
// keeps the form open and shows its "Couldn't add" toast inside the sheet, which covers the
// tab's own toast host.
import GrimoireData
import SwiftUI

struct AddToCollectionSheet: View {
    static let notesLimit = 255
    static let copies = 1...5_000

    let model: CardDetailModel
    let print: EffectivePrint
    let toasts: ToastCenter

    @Environment(\.dismiss) private var dismiss
    @State private var finish: Finish
    @State private var condition: Condition = .nearMint
    @State private var notes = ""
    @State private var count = 1
    @State private var saving = false

    init(model: CardDetailModel, print: EffectivePrint, toasts: ToastCenter) {
        self.model = model
        self.print = print
        self.toasts = toasts
        _finish = State(initialValue: print.defaultFinish)
    }

    /// The finishes the print offers, in nonfoil, foil, etched order.
    private var finishes: [Finish] {
        print.availableFinishes.isEmpty ? [.nonfoil, .foil, .etched] : print.availableFinishes
    }

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    VStack(alignment: .leading, spacing: Spacing.xxs) {
                        Text(print.base.name)
                            .font(.typeHeadline)
                            .foregroundStyle(Color.grimoire.textStrong)
                        Text(CardDetailModel.printTitle(print.base))
                            .font(.typeSmall)
                        Text(print.base.setName)
                            .font(.typeSmall)
                            .foregroundStyle(Color.grimoire.muted)
                    }
                    .accessibilityElement(children: .combine)
                }
                Section {
                    Picker("Finish", selection: $finish) {
                        ForEach(finishes, id: \.self) { finish in
                            Text(finish.label).tag(finish)
                        }
                    }
                    Picker("Condition", selection: $condition) {
                        ForEach(Condition.allCases, id: \.self) { condition in
                            Text(condition.label).tag(condition)
                        }
                    }
                    TextField("Notes", text: Binding(get: { notes }, set: { notes = Self.capped($0) }), axis: .vertical)
                    Stepper(value: $count, in: Self.copies) {
                        LabeledContent("Copies", value: count.formatted(.number.locale(Locale(identifier: "en_US"))))
                    }
                }
            }
            .safeAreaInset(edge: .bottom) { ToastHost(center: toasts) }
            .navigationTitle(CardDetailView.addToCollection)
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Cancel") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button {
                        saving = true
                        Task {
                            let saved = await model.addToCollection(
                                print: print, finish: finish, condition: condition, notes: notes, count: count)
                            saving = false
                            if saved { dismiss() }
                        }
                    } label: {
                        Text("Save").padding(.horizontal, Spacing.xxs)
                    }
                    .buttonStyle(.filled)
                    .disabled(saving)
                }
                .sharedBackgroundVisibility(.hidden)
            }
        }
    }

    /// `text` cut at 255 code points.
    static func capped(_ text: String) -> String {
        var scalars = String.UnicodeScalarView()
        scalars.append(contentsOf: text.unicodeScalars.prefix(notesLimit))
        return String(scalars)
    }
}
