// The empty Collection (change add-ios-catalog-and-collection, Global Constraints, "App
// Strings", and Open Questions 8): no copies yet, and the ways to add them, Search and an import
// (change add-ios-collection-portability, Decision 12). Change 5 adds scanning.
import SwiftUI

struct CollectionEmptyState: View {
    static let title = "No Cards Yet"
    static let message = "Add cards from Search, or import a backup or a ManaBox export."
    static let actionTitle = "Search Cards"
    static let importTitle = "Import Cards"

    let action: () -> Void
    let importCards: () -> Void

    var body: some View {
        ContentUnavailableView {
            Label(Self.title, systemImage: "square.stack.3d.up")
        } description: {
            Text(Self.message)
        } actions: {
            Button(action: action) {
                Text(Self.actionTitle)
                    .foregroundStyle(Color.grimoire.onAccent)
                    .frame(minHeight: Size.controlHeight)
            }
            .buttonStyle(.borderedProminent)
            .tint(Color.grimoire.accent)
            Button(action: importCards) {
                Label(Self.importTitle, systemImage: "square.and.arrow.down")
                    .padding(.horizontal, Spacing.lg)
                    .frame(minHeight: Size.controlHeight)
                    .overlay(Capsule().strokeBorder(Color.grimoire.controlBorder))
                    .contentShape(Capsule())
            }
            .buttonStyle(.borderless)
        }
    }
}
