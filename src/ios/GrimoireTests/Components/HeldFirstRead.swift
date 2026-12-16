// A gate for tests of late answers (change add-ios-catalog-and-collection, the whole-change
// review's fix B4): the first caller of `pass()` waits until `release()`, so a read that reads,
// then passes, answers what it read before a later read that started after it.
import Synchronization

final class HeldFirstRead: Sendable {
    private struct State {
        var calls = 0
        var released = false
        var waiter: CheckedContinuation<Void, Never>?
    }

    private let state = Mutex(State())

    /// How many calls reached `pass()`.
    var calls: Int { state.withLock { $0.calls } }

    func pass() async {
        let first = state.withLock { state -> Bool in
            state.calls += 1
            return state.calls == 1
        }
        guard first else { return }
        await withCheckedContinuation { continuation in
            let go = state.withLock { state -> Bool in
                if state.released { return true }
                state.waiter = continuation
                return false
            }
            if go { continuation.resume() }
        }
    }

    func release() {
        let waiter = state.withLock { state -> CheckedContinuation<Void, Never>? in
            state.released = true
            defer { state.waiter = nil }
            return state.waiter
        }
        waiter?.resume()
    }
}
