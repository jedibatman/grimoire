// The refresher's request limiter (change add-ios-catalog-and-collection, Decision 7): one
// request in flight, each starting at least 600 ms after the previous one started. Time is a
// test clock that moves only when the limiter sleeps or the test says so.
import Foundation
import Synchronization
import Testing
@testable import GrimoireData

struct RateLimiterTests {
    /// A clock that moves only when told to; `sleep` moves it and records the wait.
    final class TestClock: Sendable {
        static let start = Date(timeIntervalSince1970: 1_800_000_000)
        private let state = Mutex((now: TestClock.start, sleeps: [Duration]()))

        func now() -> Date { state.withLock { $0.now } }
        var sleeps: [Duration] { state.withLock { $0.sleeps } }

        func advance(_ duration: Duration) {
            state.withLock { $0.now += Double(duration.components.seconds) + Double(duration.components.attoseconds) / 1e18 }
        }

        func sleep(_ duration: Duration) async throws {
            try Task.checkCancellation()
            state.withLock {
                $0.sleeps.append(duration)
                $0.now += Double(duration.components.seconds) + Double(duration.components.attoseconds) / 1e18
            }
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
