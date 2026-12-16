// The empty Collection (change add-ios-catalog-and-collection, Global Constraints, "App
// Strings", and Open Questions 8): no copies yet, and a way to add them. Changes 4 and 5 change
// its strings and action (Scan Cards once scanning exists).
import SwiftUI

struct CollectionEmptyState: View {
    static let title = "No Cards Yet"
    static let message = "Add cards from Search."
    static let actionTitle = "Search Cards"

    let action: () -> Void

    var body: some View {
        ContentUnavailableView {
            Label(Self.title, systemImage: "square.stack.3d.up")
        } description: {
            Text(Self.message)
        } actions: {
            Button(action: action) {
                Text(Self.actionTitle)
                    .frame(minHeight: Size.controlHeight)
            }
            .buttonStyle(.borderedProminent)
            .tint(Color.grimoire.accent)
        }
    }
}
