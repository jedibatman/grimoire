// Recently viewed cards (change add-ios-catalog-and-collection, migration 0012): newest
// first, a repeat view moves a card to the top, and only the 20 newest are kept.
import Foundation
import GRDB
import Synchronization
import Testing
@testable import GrimoireData

struct RecentCardViewsTests {
    /// A clock that moves one second each time it is read.
    private final class Clock: Sendable {
        private let next = Mutex(Date(timeIntervalSince1970: 1_800_000_000))

        func now() -> Date {
            next.withLock { date in
                defer { date += 1 }
                return date
            }
        }
    }

    private static func oracle(_ n: Int) -> UUID {
        UUID(uuidString: String(format: "0d000000-0000-4000-8000-%012ld", n))!
    }

    private static func views() throws -> (UserDatabase, RecentCardViews) {
        let user = try UserDatabase.inMemory()
        let clock = Clock()
        return (user, RecentCardViews(user: user, now: { clock.now() }))
    }

    @Test func viewsComeBackNewestFirst() async throws {
        let (_, views) = try Self.views()
        #expect(try await views.recent().isEmpty)
        for n in 1...3 { try await views.recordView(oracleID: Self.oracle(n)) }
        #expect(try await views.recent() == [Self.oracle(3), Self.oracle(2), Self.oracle(1)])
    }

    @Test func aRepeatViewMovesTheCardToTheTopWithoutADuplicate() async throws {
        let (user, views) = try Self.views()
        for n in 1...3 { try await views.recordView(oracleID: Self.oracle(n)) }
        try await views.recordView(oracleID: Self.oracle(1))
        #expect(try await views.recent() == [Self.oracle(1), Self.oracle(3), Self.oracle(2)])
        let rows = try await user.writer.read { db in try Int.fetchOne(db, sql: "SELECT count(*) FROM recent_card_views") }
        #expect(rows == 3)
        // Stored as the lower-case id and a whole-second timestamp.
        let stored = try await user.writer.read { db in
            try Row.fetchOne(db, sql: "SELECT oracle_id, viewed_at FROM recent_card_views ORDER BY viewed_at DESC LIMIT 1")
                .map { [$0["oracle_id"] as String, $0["viewed_at"] as String] }
        }
        #expect(stored == [Self.oracle(1).uuidString.lowercased(), Timestamp.string(from: Date(timeIntervalSince1970: 1_800_000_003))])
    }

    @Test func aRepeatViewInTheSameSecondStillMovesTheCardToTheTop() async throws {
        let user = try UserDatabase.inMemory()
        let frozen = Date(timeIntervalSince1970: 1_800_000_000)
        let views = RecentCardViews(user: user, now: { frozen })
        // oracle(1) sorts before oracle(2), so a tie would put oracle(2) first.
        try await views.recordView(oracleID: Self.oracle(1))
        try await views.recordView(oracleID: Self.oracle(2))
        try await views.recordView(oracleID: Self.oracle(1))
        #expect(try await views.recent() == [Self.oracle(1), Self.oracle(2)])
    }

    @Test func aViewWithTheClockSetBackStillMovesTheCardToTheTop() async throws {
        let user = try UserDatabase.inMemory()
        let times = Mutex([1_800_000_100.0, 1_800_000_000.0])
        let views = RecentCardViews(user: user, now: { Date(timeIntervalSince1970: times.withLock { $0.removeFirst() }) })
        try await views.recordView(oracleID: Self.oracle(2))
        try await views.recordView(oracleID: Self.oracle(1))
        #expect(try await views.recent() == [Self.oracle(1), Self.oracle(2)])
    }

    @Test func the21stDistinctViewLeavesThe20Newest() async throws {
        let (user, views) = try Self.views()
        for n in 1...21 { try await views.recordView(oracleID: Self.oracle(n)) }
        #expect(try await views.recent() == (2...21).reversed().map(Self.oracle))
        let rows = try await user.writer.read { db in try Int.fetchOne(db, sql: "SELECT count(*) FROM recent_card_views") }
        #expect(rows == 20)
    }
}
