// Toasts (change add-ios-catalog-and-collection, Decision 17): one toast at a time, at most one
// action; a toast without an action leaves after 5 seconds, one with an action stays until it
// is dismissed, replaced, or its screen disappears; each toast is announced once, however many
// hosts show it. The clock is a sleep the test releases.
import Foundation
import Synchronization
import Testing

@testable import Grimoire

/// A sleep that waits until the test releases it, and remembers each duration asked for.
final class ManualSleep: Sendable {
    private let waiters = Mutex<[(duration: Duration, continuation: CheckedContinuation<Void, any Error>)]>([])

    var sleep: @Sendable (Duration) async throws -> Void {
        { [self] duration in
            try await withCheckedThrowingContinuation { continuation in
                waiters.withLock { $0.append((duration, continuation)) }
            }
        }
    }

    var pending: [Duration] { waiters.withLock { $0.map(\.duration) } }

    /// Ends the oldest sleep still waiting.
    func releaseOldest() {
        let waiter = waiters.withLock { $0.isEmpty ? nil : $0.removeFirst() }
        waiter?.continuation.resume()
    }
}

@MainActor
struct ToastCenterTests {
    @Test func aToastWithoutAnActionLeavesAfterFiveSeconds() async throws {
        let clock = ManualSleep()
        let toasts = ToastCenter(sleep: clock.sleep)
        toasts.show("Saved.", key: "save")
        #expect(toasts.current?.message == "Saved.")
        try await waitUntil { clock.pending.count == 1 }
        #expect(clock.pending == [.seconds(5)])

        clock.releaseOldest()
        try await waitUntil { toasts.current == nil }
        #expect(toasts.current == nil)
    }

    @Test func aToastWithAnActionStays() async throws {
        let clock = ManualSleep()
        let toasts = ToastCenter(sleep: clock.sleep)
        toasts.show("Added 1 card.", key: "add-one", action: ToastCenter.Action(title: "Undo") {})
        try await Task.sleep(for: .milliseconds(100))
        #expect(clock.pending.isEmpty)
        #expect(toasts.current?.action?.title == "Undo")
    }

    @Test func aToastWithTheSameKeyReplacesTheOldOne() async throws {
        let clock = ManualSleep()
        let toasts = ToastCenter(sleep: clock.sleep)
        toasts.show("First.", key: "add-one")
        try await waitUntil { clock.pending.count == 1 }
        toasts.show("Second.", key: "add-one")
        #expect(toasts.current?.message == "Second.")
        try await waitUntil { clock.pending.count == 2 }

        clock.releaseOldest()                              // the first toast's 5 seconds end
        try await Task.sleep(for: .milliseconds(100))
        #expect(toasts.current?.message == "Second.")      // they do not dismiss the second
        clock.releaseOldest()
        try await waitUntil { toasts.current == nil }
    }

    @Test func leavingTheOwningScreenDismissesAnActionToast() {
        let toasts = ToastCenter(sleep: ManualSleep().sleep)
        toasts.show("Added 1 card.", key: "add-one", action: ToastCenter.Action(title: "Undo") {})
        toasts.dismiss(key: "quick-add")                   // another screen's key: kept
        #expect(toasts.current != nil)
        toasts.dismiss(key: "add-one")
        #expect(toasts.current == nil)
    }

    @Test func leavingTheOwningScreenKeepsAToastWithoutAnAction() {
        let toasts = ToastCenter(sleep: ManualSleep().sleep)
        toasts.show("Saved.", key: "save")
        toasts.dismiss(key: "save")                        // it leaves after its 5 seconds instead
        #expect(toasts.current?.message == "Saved.")
    }

    @Test func theActionRunsOnceAndDismissesTheToast() {
        let toasts = ToastCenter(sleep: ManualSleep().sleep)
        let runs = Mutex(0)
        toasts.show("Added 1 card.", key: "add-one", action: ToastCenter.Action(title: "Undo") { runs.withLock { $0 += 1 } })
        toasts.performAction()
        toasts.performAction()
        #expect(runs.withLock { $0 } == 1)
        #expect(toasts.current == nil)
    }

    @Test func aSwipeDismissesTheToast() {
        let toasts = ToastCenter(sleep: ManualSleep().sleep)
        toasts.show("Added 1 card.", key: "add-one", action: ToastCenter.Action(title: "Undo") {})
        toasts.dismiss()
        #expect(toasts.current == nil)
    }

    @Test func eachToastIsAnnouncedOnceWhateverTheNumberOfHosts() {
        final class Announced { var messages: [String] = [] }
        let announced = Announced()
        let toasts = ToastCenter(sleep: ManualSleep().sleep, announce: { announced.messages.append($0) })
        toasts.show("Added 1.", key: "add-one", action: .init(title: "Undo") {})
        toasts.show("Removed.", key: "add-one")
        toasts.dismiss()
        #expect(announced.messages == ["Added 1.", "Removed."])
    }
}
