// Helpers for the mutation tests (tasks 7.1 to 7.7): an injected clock and id source, and raw
// reads of the copies table, so a test sees exactly the text the service stored.
import Foundation
import GRDB
import GrimoireData
import Synchronization
@testable import GrimoireCollection

/// A clock a test sets and moves; it starts at `start`.
final class TestClock: Sendable {
    private let date: Mutex<Date>

    init(_ start: Date = CollectionCatalogFixture.sourceDate) { date = Mutex(start) }

    func now() -> Date { date.withLock { $0 } }
    func set(_ value: Date) { date.withLock { $0 = value } }
    func advance(_ seconds: TimeInterval) { date.withLock { $0 = $0.addingTimeInterval(seconds) } }
}

/// Ids `<prefix>-0000-4000-8000-<n as 12 hex digits>` for n = 1, 2, …, or the listed ids in turn.
final class TestIDs: Sendable {
    private let state: Mutex<(next: Int, queued: [UUID])>
    private let prefix: String

    init(prefix: String = "a0000000", queued: [UUID] = []) {
        self.prefix = prefix
        state = Mutex((1, queued))
    }

    func next() -> UUID {
        state.withLock { state in
            if !state.queued.isEmpty { return state.queued.removeFirst() }
            defer { state.next += 1 }
            return Self.id(prefix, state.next)
        }
    }

    static func id(_ prefix: String, _ n: Int) -> UUID {
        UUID(uuidString: String(format: "\(prefix)-0000-4000-8000-%012lx", n))!
    }
}

extension CollectionCatalogFixture {
    /// A service over this fixture with the test clock and ids.
    func service(clock: TestClock, ids: TestIDs, catalog: EffectiveCatalog? = nil) -> CollectionService {
        CollectionService(
            user: user, catalog: catalog ?? effective, now: { clock.now() }, newID: { ids.next() })
    }

    /// Every `copies` row as stored, in id order.
    func rows() async throws -> [StoredCopy] {
        try await user.writer.read { db in
            try Row.fetchAll(db, sql: "SELECT * FROM copies ORDER BY id").map(StoredCopy.init)
        }
    }

    /// The stored row of one copy.
    func row(_ id: UUID) async throws -> StoredCopy? {
        try await user.writer.read { db in
            try Row.fetchOne(db, sql: "SELECT * FROM copies WHERE id = ?", arguments: [id.uuidString.lowercased()])
                .map(StoredCopy.init)
        }
    }

    /// The number of stored copies.
    func copyCount() async throws -> Int {
        try await user.writer.read { db in try Int.fetchOne(db, sql: "SELECT count(*) FROM copies") ?? 0 }
    }
}

/// A `copies` row's stored text by column; every column of `copies` is text or null.
struct StoredCopy: Equatable, Sendable {
    let values: [String: String?]

    init(_ row: Row) {
        values = Dictionary(uniqueKeysWithValues: row.columnNames.map { ($0, row[$0] as String?) })
    }

    subscript(_ column: String) -> String? { values[column] ?? nil }
}

/// The text `Timestamp` stores for `seconds` past the fixture's source date.
func storedTime(_ seconds: TimeInterval) -> String {
    Timestamp.string(from: CollectionCatalogFixture.sourceDate.addingTimeInterval(seconds))
}

func uuid(_ n: Int) -> UUID { UUID(uuidString: copyID(n))! }
