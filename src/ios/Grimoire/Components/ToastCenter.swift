// Toasts (change add-ios-catalog-and-collection, Decision 17): one toast above the tab bar,
// with a message and at most one action. The newest toast replaces whatever is shown; its key
// names the screen that owns it, so that screen can dismiss its own toast when it disappears
// and leave another screen's alone. A toast with an action stays until it is dismissed (a
// swipe), replaced, or its screen disappears; others leave after 5 seconds, even when their
// screen disappears first. VoiceOver announces each toast once, here, rather than in each host:
// every visited tab and an open sheet keep a host of their own.
import Foundation
import Observation
import SwiftUI

@MainActor @Observable
final class ToastCenter {
    struct Action {
        let title: String
        let perform: @MainActor () -> Void
    }

    struct Toast: Identifiable {
        let id: UUID
        let key: String
        let message: String
        let action: Action?
    }

    /// How long a toast without an action stays.
    static let lifetime: Duration = .seconds(5)

    private(set) var current: Toast?

    @ObservationIgnored private let sleep: @Sendable (Duration) async throws -> Void
    @ObservationIgnored private let announce: @MainActor (String) -> Void
    @ObservationIgnored private var timer: Task<Void, Never>?

    /// `announce` tells VoiceOver a toast's message; tests replace it.
    init(
        sleep: @escaping @Sendable (Duration) async throws -> Void = { try await Task.sleep(for: $0) },
        announce: @escaping @MainActor (String) -> Void = { AccessibilityNotification.Announcement($0).post() }
    ) {
        self.sleep = sleep
        self.announce = announce
    }

    /// Shows `message` in place of any toast shown now. Without an action it leaves after
    /// `lifetime`.
    func show(_ message: String, key: String, action: Action? = nil) {
        let toast = Toast(id: UUID(), key: key, message: message, action: action)
        current = toast
        announce(message)
        timer?.cancel()
        timer = nil
        guard action == nil else { return }
        let sleep = sleep
        timer = Task { [weak self] in
            do { try await sleep(Self.lifetime) } catch { return }
            // Only this toast: a timer that outlives its toast leaves the replacement alone.
            guard let self, self.current?.id == toast.id else { return }
            self.current = nil
        }
    }

    /// Dismisses the toast shown now (the reader swiped it away).
    func dismiss() {
        timer?.cancel()
        timer = nil
        current = nil
    }

    /// Dismisses the toast shown now when `key` owns it and it has an action: its screen
    /// disappeared. A toast without an action leaves on its timer.
    func dismiss(key: String) {
        guard current?.key == key, current?.action != nil else { return }
        dismiss()
    }

    /// Runs the shown toast's action once and dismisses the toast.
    func performAction() {
        guard let action = current?.action else { return }
        dismiss()
        action.perform()
    }
}
