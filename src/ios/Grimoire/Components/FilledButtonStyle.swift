// The design system's filled button on the phone (change readable-ios-filled-buttons, Decision
// 1). It draws its own fill: the system's prominent button has white text, which is hard to read
// on the dark palette's light gold, and fades its text into the fill while it is pressed.
import SwiftUI

struct FilledButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        FilledButtonLabel(label: configuration.label, isPressed: configuration.isPressed)
    }
}

extension ButtonStyle where Self == FilledButtonStyle {
    /// A view's one filled action. In a toolbar, hide the item's shared background, or iOS draws
    /// its glass around the fill.
    static var filled: FilledButtonStyle { FilledButtonStyle() }
}

/// What `FilledButtonStyle` draws, apart from it so that a test can draw the pressed state.
struct FilledButtonLabel<Label: View>: View {
    let label: Label
    let isPressed: Bool

    @Environment(\.isEnabled) private var isEnabled

    var body: some View {
        label
            .foregroundStyle(isEnabled ? Color.grimoire.onAccent : Color.grimoire.muted)
            .multilineTextAlignment(.center)
            // As tall as the system's bordered button beside it on Add Cards.
            .padding(.horizontal, Spacing.md)
            .padding(.vertical, 7)
            .frame(minHeight: Size.controlHeight)
            .background(fill, in: Capsule())
            .contentShape(Capsule())
            .animation(Motion.fast, value: isPressed)
    }

    private var fill: Color {
        guard isEnabled else { return Color(uiColor: .secondarySystemFill) }
        return isPressed ? Color.grimoire.accentStrong : Color.grimoire.accent
    }
}
