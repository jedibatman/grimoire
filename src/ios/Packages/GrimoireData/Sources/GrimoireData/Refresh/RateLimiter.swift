// The one limiter in front of Scryfall's `/cards/collection` (change
// add-ios-catalog-and-collection, Decision 7): one request in flight, and each request
// starting at least 600 ms after the previous one started, at most 1.67 a second. Time and
// waiting are injected, so tests drive it with a test clock.
import Foundation

actor RateLimiter {
    static let defaultSpacing: Duration = .milliseconds(600)

    private let spacing: TimeInterval
    private let now: @Sendable () -> Date
    private let sleep: @Sendable (Duration) async throws -> Void

    private var lastStart: Date?
    private var busy = false
    private var waiting: [CheckedContinuation<Void, Never>] = []

    init(spacing: Duration = RateLimiter.defaultSpacing,
         now: @escaping @Sendable () -> Date,
         sleep: @escaping @Sendable (Duration) async throws -> Void) {
        self.spacing = Double(spacing.components.seconds) + Double(spacing.components.attoseconds) / 1e18
        self.now = now
        self.sleep = sleep
    }

    /// Runs `body` once no other body is running and the spacing since the previous start has
    /// passed. Throws `CancellationError` without running it when the task is cancelled first.
    func run<T: Sendable>(_ body: @Sendable () async throws -> T) async throws -> T {
        await acquire()
        defer { release() }
        if let lastStart {
            let remaining = lastStart.timeIntervalSince(now()) + spacing
            // Whole milliseconds, never more than a microsecond short of the rule.
            let milliseconds = (remaining * 1_000 - 0.001).rounded(.up)
            if milliseconds > 0 { try await sleep(.milliseconds(Int64(milliseconds))) }
        }
        try Task.checkCancellation()
        lastStart = now()
        return try await body()
    }

    /// Waits its turn; a task cancelled while queued still waits, then throws unsent.
    private func acquire() async {
        if !busy {
            busy = true
            return
        }
        await withCheckedContinuation { waiting.append($0) }
    }

    /// Hands the turn to the next waiter, or frees it.
    private func release() {
        if waiting.isEmpty {
            busy = false
        } else {
            waiting.removeFirst().resume()
        }
    }
}
