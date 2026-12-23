// The design system's flat surface panel on the phone (change improve-ios-card-detail,
// Decision 4): card detail's Oracle text and legality sit in one.
import SwiftUI

extension View {
    /// Pads the view and sets it, full width and leading, on a bordered surface.
    func surfacePanel() -> some View {
        padding(Padding.panel)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(Color.grimoire.surface, in: RoundedRectangle(cornerRadius: Radius.lg))
            .overlay(RoundedRectangle(cornerRadius: Radius.lg).strokeBorder(Color.grimoire.border))
    }
}
