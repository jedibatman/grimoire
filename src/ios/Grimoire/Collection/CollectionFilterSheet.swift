// The Collection tab's filters (change add-ios-catalog-and-collection, Decision 19 and Global
// Constraints, "App Strings"): Finish (All, Nonfoil, Foil, Etched, and Unknown only when a
// group has it), Condition (All and the six labels), and Price (All, Priced, No Price). The
// sheet edits a draft; Done applies it as one change, and Clear Filters empties it.
import GrimoireCollection
import GrimoireData
import SwiftUI

struct CollectionFilterSheet: View {
    static let title = "Filters"

    let model: CollectionModel

    @Environment(\.dismiss) private var dismiss
    @State private var finish: Finish?
    @State private var condition: Condition?
    @State private var price: PriceFilter

    init(model: CollectionModel) {
        self.model = model
        _finish = State(initialValue: model.finishFilter)
        _condition = State(initialValue: model.conditionFilter)
        _price = State(initialValue: model.priceFilter)
    }

    private var finishes: [Finish] {
        model.hasUnknownFinish || finish == .unknown ? [.nonfoil, .foil, .etched, .unknown] : [.nonfoil, .foil, .etched]
    }

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    Picker("Finish", selection: $finish) {
                        Text("All").tag(Finish?.none)
                        ForEach(finishes, id: \.self) { finish in
                            Text(finish.label).tag(Optional(finish))
                        }
                    }
                    Picker("Condition", selection: $condition) {
                        Text("All").tag(Condition?.none)
                        ForEach(Condition.allCases, id: \.self) { condition in
                            Text(condition.label).tag(Optional(condition))
                        }
                    }
                    Picker("Price", selection: $price) {
                        ForEach([PriceFilter.all, .priced, .noPrice], id: \.self) { price in
                            Text(CollectionModel.priceLabel(price)).tag(price)
                        }
                    }
                }
                Section {
                    Button("Clear Filters") {
                        finish = nil
                        condition = nil
                        price = .all
                    }
                    .disabled(finish == nil && condition == nil && price == .all)
                }
            }
            .navigationTitle(Self.title)
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("Done") {
                        let (finish, condition, price) = (finish, condition, price)
                        Task { await model.setFilters(finish: finish, condition: condition, price: price) }
                        dismiss()
                    }
                }
            }
        }
    }
}
