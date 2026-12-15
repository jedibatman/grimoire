// The refresher's request limiter (change add-ios-catalog-and-collection, Decision 7): one
// request in flight, each starting at least 600 ms after the previous one started. Time is a
// test clock that moves only when the limiter sleeps or the test says so.
import Foundation
import Synchronization
import Testing
@testable import GrimoireData

struct RateLimiterTests {
    /// A clock that moves only when told to. A `sleep` of up to 600 s (any request spacing,
    /// retry, or `Retry-After` wait) moves it and is recorded; a longer one (the end of a
    /// back-off hour) waits until the test moves the clock past its end.
    final class TestClock: Sendable {
        static let start = Date(timeIntervalSince1970: 1_800_000_000)
        static let autoAdvanceLimit: Duration = .seconds(600)

        private struct Parked {
            let id: UUID, until: Date
            let continuation: CheckedContinuation<Void, any Error>
        }
        private struct State {
            var now = TestClock.start
            var sleeps: [Duration] = []
            var parked: [Parked] = []
        }
        private let state = Mutex(State())

        func now() -> Date { state.withLock { $0.now } }
        var sleeps: [Duration] { state.withLock { $0.sleeps } }
        var parkedCount: Int { state.withLock { $0.parked.count } }

        func advance(_ duration: Duration) { move(by: duration, recording: false) }

        func sleep(_ duration: Duration) async throws {
            try Task.checkCancellation()
            if duration <= Self.autoAdvanceLimit {
                move(by: duration, recording: true)
                return
            }
            let id = UUID()
            try await withTaskCancellationHandler {
                try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, any Error>) in
                    let cancelled = state.withLock { state -> Bool in
                        if Task.isCancelled { return true }
                        state.parked.append(Parked(id: id, until: state.now + Self.seconds(duration), continuation: continuation))
                        return false
                    }
                    if cancelled { continuation.resume(throwing: CancellationError()) }
                }
            } onCancel: {
                let parked = state.withLock { state -> Parked? in
                    guard let index = state.parked.firstIndex(where: { $0.id == id }) else { return nil }
                    return state.parked.remove(at: index)
                }
                parked?.continuation.resume(throwing: CancellationError())
            }
        }

        private func move(by duration: Duration, recording: Bool) {
            let woken = state.withLock { state -> [Parked] in
                if recording { state.sleeps.append(duration) }
                state.now += Self.seconds(duration)
                let now = state.now
                let woken = state.parked.filter { $0.until <= now }
                state.parked.removeAll { $0.until <= now }
                return woken
            }
            woken.forEach { $0.continuation.resume() }
        }

        private static func seconds(_ duration: Duration) -> TimeInterval {
            Double(duration.components.seconds) + Double(duration.components.attoseconds) / 1e18
        }

        /// Milliseconds from the start to `date`, rounded.
        static func milliseconds(_ date: Date) -> Int { Int((date.timeIntervalSince(start) * 1_000).rounded()) }
    }

    /// Records when each body starts and the most bodies running at once.
    final class Tracker: Sendable {
        private let state = Mutex((starts: [Date](), running: 0, most: 0))
        var starts: [Date] { state.withLock { $0.starts } }
        var most: Int { state.withLock { $0.most } }

        func begin(at date: Date) {
            state.withLock {
                $0.starts.append(date)
                $0.running += 1
                $0.most = max($0.most, $0.running)
            }
        }

        func end() { state.withLock { $0.running -= 1 } }
    }

    private static func limiter(_ clock: TestClock) -> RateLimiter {
        RateLimiter(now: { clock.now() }, sleep: { try await clock.sleep($0) })
    }

    @Test func threeRequestsStartAt0And600And1200MillisecondsNeverTwoInFlight() async throws {
        let clock = TestClock()
        let limiter = Self.limiter(clock)
        let tracker = Tracker()
        try await withThrowingTaskGroup(of: Void.self) { group in
            for _ in 0..<3 {
                group.addTask {
                    try await limiter.run {
                        tracker.begin(at: clock.now())
                        // Real time passes while the clock stands still, so a limiter that let a
                        // second request start before this one ended would show two in flight.
                        try await Task.sleep(for: .milliseconds(20))
                        tracker.end()
                    }
                }
            }
            try await group.waitForAll()
        }
        #expect(tracker.starts.map(TestClock.milliseconds) == [0, 600, 1_200])
        #expect(tracker.most == 1)
        #expect(clock.sleeps == [.milliseconds(600), .milliseconds(600)])
    }

    @Test func aRequestLongAfterThePreviousOneStartsAtOnce() async throws {
        let clock = TestClock()
        let limiter = Self.limiter(clock)
        try await limiter.run {}
        clock.advance(.seconds(2))
        try await limiter.run {}
        #expect(clock.sleeps.isEmpty)
    }

    @Test func aRequestSoonAfterThePreviousOneWaitsOnlyTheRest() async throws {
        let clock = TestClock()
        let limiter = Self.limiter(clock)
        let tracker = Tracker()
        try await limiter.run { tracker.begin(at: clock.now()); tracker.end() }
        clock.advance(.milliseconds(250))
        try await limiter.run { tracker.begin(at: clock.now()); tracker.end() }
        #expect(clock.sleeps == [.milliseconds(350)])
        #expect(tracker.starts.map(TestClock.milliseconds) == [0, 600])
    }

    @Test func spacingCountsFromThePreviousStartNotItsEnd() async throws {
        let clock = TestClock()
        let limiter = Self.limiter(clock)
        let tracker = Tracker()
        try await limiter.run {
            tracker.begin(at: clock.now())
            clock.advance(.milliseconds(400))   // the request takes 400 ms
            tracker.end()
        }
        try await limiter.run { tracker.begin(at: clock.now()); tracker.end() }
        #expect(clock.sleeps == [.milliseconds(200)])
        #expect(tracker.starts.map(TestClock.milliseconds) == [0, 600])
    }

    @Test func aLongSleepWaitsUntilTheClockPassesItsEnd() async throws {
        let clock = TestClock()
        let woke = Task { try await clock.sleep(.seconds(3_600)) }
        let deadline = ContinuousClock.now + .seconds(2)
        while clock.parkedCount == 0 {
            try #require(ContinuousClock.now < deadline)
            try await Task.sleep(for: .milliseconds(2))
        }
        clock.advance(.seconds(3_599))
        #expect(clock.parkedCount == 1)
        clock.advance(.seconds(1))
        try await woke.value
        #expect(clock.parkedCount == 0 && clock.sleeps.isEmpty)

        let cancelled = Task { try await clock.sleep(.seconds(3_600)) }
        cancelled.cancel()
        await #expect(throws: CancellationError.self) { try await cancelled.value }
    }

    @Test func aBodyThatThrowsFreesTheLimiterAndStillCountsAsAStart() async throws {
        let clock = TestClock()
        let limiter = Self.limiter(clock)
        struct Boom: Error {}
        await #expect(throws: Boom.self) { try await limiter.run { throw Boom() } }
        let tracker = Tracker()
        try await limiter.run { tracker.begin(at: clock.now()); tracker.end() }
        #expect(tracker.starts.map(TestClock.milliseconds) == [600])
    }

    @Test func aCancelledWaitThrowsAndFreesTheLimiter() async throws {
        let clock = TestClock()
        let limiter = Self.limiter(clock)
        try await limiter.run {}
        let cancelled = Task {
            withUnsafeCurrentTask { $0?.cancel() }
            try await limiter.run { _ = Issue.record("a cancelled request ran") }
        }
        await #expect(throws: CancellationError.self) { try await cancelled.value }
        let tracker = Tracker()
        try await limiter.run { tracker.begin(at: clock.now()); tracker.end() }
        #expect(tracker.starts.count == 1)
    }
}
