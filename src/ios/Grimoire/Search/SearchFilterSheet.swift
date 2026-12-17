// The Search tab's filters (change add-ios-catalog-and-collection, Decision 4 and Global
// Constraints, "App Strings"): a set, rarities, colour identity letters, and card types, as the
// web offers them. The sheet edits a draft; Done applies it, Clear Filters empties it. Each
// colour shows its mana symbol and is read by its colour name (change
// add-ios-symbol-and-print-images, Decision 4).
import GrimoireData
import SwiftUI

struct SearchFilterSheet: View {
    static let title = "Filters"
    static let colors = ["W", "U", "B", "R", "G", "C"]
    /// The web's colour labels, read by VoiceOver.
    static let colorNames = ["W": "White", "U": "Blue", "B": "Black", "R": "Red", "G": "Green", "C": "Colorless"]

    let model: CatalogSearchModel

    @Environment(\.dismiss) private var dismiss
    @State private var draft: CatalogSearchFilters

    init(model: CatalogSearchModel) {
        self.model = model
        _draft = State(initialValue: model.filters)
    }

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    Picker("Set", selection: $draft.setCode) {
                        Text("Any Set").tag(String?.none)
                        ForEach(model.setOptions) { set in
                            Text("\(set.name) (\(TextCase.upper(set.code)))").tag(Optional(set.code))
                        }
                    }
                    .pickerStyle(.navigationLink)
                }
                Section("Rarity") {
                    ForEach(model.rarityOptions, id: \.self) { rarity in
                        Toggle(Self.label(rarity), isOn: member(rarity, of: \.rarities))
                    }
                }
                Section("Colors") {
                    ForEach(Self.colors, id: \.self) { color in
                        Toggle(isOn: member(color, of: \.colors)) {
                            // Read from the model, so a sheet opened before the table loads
                            // shows the bare letter and draws the symbol once it arrives.
                            if model.symbolTable.symbol("{\(color)}") != nil {
                                SymbolImage("{\(color)}", table: model.symbolTable, textStyle: .body)
                            } else {
                                Text(color)
                            }
                        }
                        // Read as a toggle named by the colour alone, not by the symbol's text.
                        .accessibilityRepresentation {
                            Toggle(Self.colorNames[color] ?? color, isOn: member(color, of: \.colors))
                        }
                    }
                }
                Section("Card Type") {
                    ForEach(model.typeOptions, id: \.self) { type in
                        Toggle(type, isOn: Binding(
                            get: { draft.types.contains(type) },
                            set: { on in
                                draft.types.removeAll { $0 == type }
                                if on { draft.types.append(type) }
                            }))
                    }
                }
                Section {
                    Button("Clear Filters") { draft = CatalogSearchFilters() }
                        .disabled(draft.count == 0)
                }
            }
            .navigationTitle(Self.title)
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("Done") {
                        model.updateFilters(draft)
                        dismiss()
                    }
                }
            }
            .task { await model.loadFilterOptions() }
        }
    }

    private func member(_ value: String, of keyPath: WritableKeyPath<CatalogSearchFilters, Set<String>>) -> Binding<Bool> {
        Binding(
            get: { draft[keyPath: keyPath].contains(value) },
            set: { on in
                if on { draft[keyPath: keyPath].insert(value) } else { draft[keyPath: keyPath].remove(value) }
            })
    }

    /// A rarity token with a capital first letter: `mythic` reads "Mythic".
    static func label(_ rarity: String) -> String {
        rarity.prefix(1).uppercased() + rarity.dropFirst().replacingOccurrences(of: "_", with: " ")
    }
}
