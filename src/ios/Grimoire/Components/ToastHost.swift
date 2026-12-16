// Where toasts show (change add-ios-catalog-and-collection, Decision 17): the shown toast, its
// message and at most one action, placed by its container above the tab bar. It slides in from
// the bottom, or fades under Reduce Motion; a swipe down dismisses it. ToastCenter, not the
// host, has VoiceOver announce the message, since several hosts can show one toast.
import SwiftUI

struct ToastHost: View {
    let center: ToastCenter

    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    /// How far a downward swipe travels before it dismisses the toast.
    private static let swipeDistance: CGFloat = 24

    var body: some View {
        ZStack {
            if let toast = center.current {
                card(toast)
                    .id(toast.id)
                    .transition(reduceMotion ? .opacity : .move(edge: .bottom).combined(with: .opacity))
            }
        }
        .animation(Motion.fast, value: center.current?.id)
    }

    private func card(_ toast: ToastCenter.Toast) -> some View {
        HStack(spacing: Spacing.md) {
            Text(toast.message)
                .font(.typeSmall)
                .foregroundStyle(Color.grimoire.text)
                .frame(maxWidth: .infinity, alignment: .leading)
            if let action = toast.action {
                Button {
                    center.performAction()
                } label: {
                    // The frame inside the label, so the whole 44-point square takes the tap.
                    Text(action.title)
                        .frame(minWidth: Size.controlHeight, minHeight: Size.controlHeight)
                        .contentShape(Rectangle())
                }
                .font(.typeHeadline)
            }
        }
        .padding(.horizontal, Spacing.lg)
        .padding(.vertical, Spacing.sm)
        .frame(minHeight: Size.controlHeight)
        .background(Color.grimoire.surfaceRaised, in: RoundedRectangle(cornerRadius: Radius.lg))
        .overlay(RoundedRectangle(cornerRadius: Radius.lg).strokeBorder(Color.grimoire.border))
        .shadow(color: Color.grimoire.shadow, radius: Elevation.popover.radius, y: Elevation.popover.y)
        .padding(.horizontal, Padding.panel)
        .padding(.bottom, Spacing.sm)
        .gesture(DragGesture().onEnded { value in
            if value.translation.height > Self.swipeDistance { center.dismiss() }
        })
        .accessibilityElement(children: .contain)
        .accessibilityAction(.escape) { center.dismiss() }
    }
}
