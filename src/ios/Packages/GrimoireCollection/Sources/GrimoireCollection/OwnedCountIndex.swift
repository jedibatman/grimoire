// Owned counts from one in-memory index (design, Decision 15, and `collection-management`
// "Owned Count Lookup"): the owner's copies per print id, mapped to Oracle cards through the
// catalog. Only copies whose print is in this catalog count; a print-less copy never does.
//
// The index observes `copies` with a `DatabaseRegionObservation`, as `changes()` does. GRDB
// calls its `onChange` on the writer's queue as each commit completes, before the write returns
// to its caller, so a read after any write (the service's or another's) sees a new generation
// and rebuilds; readers of one generation share one build.
import Foundation
import GRDB
import GrimoireData
import Synchronization

final class OwnedCountIndex: Sendable {
    struct Counts: Sendable {
        var byPrint: [UUID: Int] = [:]
        var byOracle: [UUID: [UUID: Int]] = [:]
    }

    private struct State {
        var generation = 0
        var observationFailed = false
        var observing: Task<Void, Never>?
        var observation: AnyDatabaseCancellable?
        var built: (generation: Int, counts: Counts)?
        var building: (generation: Int, task: Task<Counts, any Error>)?
    }

    /// How many print ids one catalog read binds.
    static let chunkSize = 500

    private let user: UserDatabase
    private let catalog: EffectiveCatalog
    private let state = Mutex(State())

    init(user: UserDatabase, catalog: EffectiveCatalog) {
        self.user = user
        self.catalog = catalog
    }

    /// The counts as of the latest commit to `copies`, built on first use and after each commit.
    func counts() async throws -> Counts {
        await startObserving()
        enum Next { case ready(Counts), wait(Int, Task<Counts, any Error>) }
        let next: Next = state.withLock { state in
            // Without the observation no commit can be seen, so every read rebuilds.
            if state.observationFailed { state.generation += 1 }
            if let built = state.built, built.generation == state.generation { return .ready(built.counts) }
            if let building = state.building, building.generation == state.generation {
                return .wait(building.generation, building.task)
            }
            let generation = state.generation
            let task = Task { try await self.build() }
            state.building = (generation, task)
            return .wait(generation, task)
        }
        switch next {
        case let .ready(counts):
            return counts
        case let .wait(generation, task):
            do {
                let counts = try await task.value
                state.withLock { state in
                    if (state.built?.generation ?? -1) < generation { state.built = (generation, counts) }
                    if state.building?.generation == generation { state.building = nil }
                }
                return counts
            } catch {
                state.withLock { state in
                    if state.building?.generation == generation { state.building = nil }
                }
                throw error
            }
        }
    }

    /// Starts the observation once; every caller waits until it is live, so no commit after
    /// a build's generation is read can go unseen.
    private func startObserving() async {
        let task = state.withLock { state in
            if let task = state.observing { return task }
            let task = Task { self.observe() }
            state.observing = task
            return task
        }
        await task.value
    }

    private func observe() {
        let observation = DatabaseRegionObservation(tracking: Table("copies")).start(
            in: user.writer,
            onError: { [weak self] _ in self?.state.withLock { $0.observationFailed = true } },
            onChange: { [weak self] _ in self?.state.withLock { $0.generation += 1 } })
        state.withLock { $0.observation = observation }
    }

    private func build() async throws -> Counts {
        let byPrint = try await user.writer.read { db in
            var counts: [UUID: Int] = [:]
            let rows = try Row.fetchCursor(db, sql: """
                SELECT catalog_print_id, count(*) FROM copies
                WHERE catalog_print_id IS NOT NULL
                GROUP BY catalog_print_id
                """)
            while let row = try rows.next() {
                if let id = UUID(uuidString: row[0] as String) { counts[id] = row[1] }
            }
            return counts
        }
        guard let store = catalog.catalog, !byPrint.isEmpty else { return Counts() }
        let texts = byPrint.keys.map(CopyRows.text)
        let oracles = try await store.database.read { db in
            var oracles: [UUID: UUID] = [:]
            for start in stride(from: 0, to: texts.count, by: Self.chunkSize) {
                let chunk = Array(texts[start..<min(start + Self.chunkSize, texts.count)])
                let placeholders = Array(repeating: "?", count: chunk.count).joined(separator: ", ")
                let rows = try Row.fetchCursor(
                    db,
                    sql: """
                        SELECT p.id, o.id FROM prints p JOIN oracle_cards o ON o.key = p.oracle_key
                        WHERE p.id IN (\(placeholders))
                        """,
                    arguments: StatementArguments(chunk))
                while let row = try rows.next() {
                    if let print = UUID(uuidString: row[0] as String), let oracle = UUID(uuidString: row[1] as String) {
                        oracles[print] = oracle
                    }
                }
            }
            return oracles
        }
        var counts = Counts()
        for (print, oracle) in oracles {
            guard let copies = byPrint[print] else { continue }
            counts.byPrint[print] = copies
            counts.byOracle[oracle, default: [:]][print] = copies
        }
        return counts
    }
}

extension CollectionService {
    /// The owner's copies of each Oracle card, with one entry per requested id; a card the
    /// owner holds nothing of, or no card of this catalog, answers 0 copies. Waits for the
    /// index, so a count is never answered before it is known.
    public func ownedCounts(oracleIDs: [UUID]) async throws -> [UUID: OwnedCount] {
        let counts = try await ownedIndex.counts()
        var answers: [UUID: OwnedCount] = [:]
        for id in oracleIDs {
            let byPrint = counts.byOracle[id] ?? [:]
            answers[id] = OwnedCount(copies: byPrint.values.reduce(0, +), byPrint: byPrint)
        }
        return answers
    }

    /// The owner's copies of one print in any finish and condition; 0 when the catalog lacks it.
    public func printCount(printID: UUID) async throws -> Int {
        try await ownedIndex.counts().byPrint[printID] ?? 0
    }
}
