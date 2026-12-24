// The catalog search performance gate (ios-application, Catalog Search Speed Gate): a
// two-token prefix search's first page over the bundled catalog, which the host app of this
// test target carries, takes under 500 ms of processor time on the simulator. `li bo` is the
// first search after the catalog opens; `of th` matches over a thousand cards, so its first
// page is full. Browsing by Rarity = common alone, with no text, holds its first page and a
// later one to the same gate.
//
// The gate is on processor time because this suite runs beside hundreds of other tests:
// elapsed time also counts the turns those take, and other simulators'.
import Darwin
import Foundation
import GRDB
import GrimoireData
import Synchronization
import Testing

struct SearchPerformanceTests {
    static let gate = Duration.milliseconds(500)

    @Test func aTwoTokenSearchsFirstPageIsUnderTheSimulatorGate() async throws {
        let search = try await MeasuredSearch()
        let lightning = try await search.page("li bo", text: "li bo")
        let broad = try await search.page("of th", text: "of th")

        #expect(lightning.page.rows.contains { $0.name == "Lightning Bolt" })
        #expect(broad.page.rows.count == 50)
        #expect(broad.page.hasMore)
        #expect(lightning.work < Self.gate)
        #expect(broad.work < Self.gate)
    }

    @Test func browsingByRarityAloneIsUnderTheSimulatorGate() async throws {
        let search = try await MeasuredSearch()
        let filters = CatalogSearchFilters(rarities: ["common"])
        let first = try await search.page("common, first page", filters: filters)
        let later = try await search.page("common, offset 500", filters: filters, offset: 500)

        #expect(first.page.rows.count == 50 && first.page.hasMore)
        #expect(later.page.rows.count == 50 && later.page.hasMore)
        #expect(Set(first.page.rows.map(\.id)).isDisjoint(with: later.page.rows.map(\.id)))
        #expect(first.work < Self.gate)
        #expect(later.work < Self.gate)
    }
}

/// A search of the bundled catalog that adds up the processor time its own work takes, on the
/// two kinds of thread it runs on: the catalog's database queue, from each read's BEGIN to its
/// COMMIT, and the executor its task is given for the Swift code outside those reads. Time
/// spent waiting, for a turn or for the disk, is not counted, nor is work the search would
/// hand to a detached task, another queue, or another connection; it does none of that today.
private struct MeasuredSearch {
    private let search: CatalogSearch
    private let reads = ReadTime()
    private let executor = MeasuringExecutor()

    init() async throws {
        let catalog = try CatalogStore.bundled()
        search = CatalogSearch(catalog: catalog)
        try await catalog.database.read { [reads] db in
            db.trace(options: .statement) { event in
                guard case .statement(let statement) = event else { return }
                reads.saw(statement.sql)
            }
        }
        reads.reset()
    }

    func page(_ name: String, text: String = "", filters: CatalogSearchFilters = CatalogSearchFilters(), offset: Int = 0)
        async throws -> (page: CatalogSearchPage, work: Duration)
    {
        reads.reset()
        _ = await executor.takeTime()
        let clock = ContinuousClock()
        let start = clock.now
        let page = try await withTaskExecutorPreference(executor) {
            try await search.search(text: text, filters: filters, offset: offset)
        }
        let elapsed = start.duration(to: clock.now)
        let read = reads.total
        let outside = await executor.takeTime()
        // Without these, a gate that no longer sees the search would pass.
        #expect(read > .zero, "No read of the catalog was measured.")
        #expect(outside > .zero, "No work outside the reads was measured.")
        print("SearchPerformanceTests: \(name): work \(read + outside) (reads \(read)), elapsed \(elapsed)")
        return (page, read + outside)
    }
}

/// The calling thread's processor time.
private func threadTime() -> Duration {
    .nanoseconds(Int64(clock_gettime_nsec_np(CLOCK_THREAD_CPUTIME_ID)))
}

/// The processor time of the catalog's reads. GRDB runs a read as one block on one thread.
private final class ReadTime: Sendable {
    private let state = Mutex<(began: Duration?, total: Duration)>((nil, .zero))

    var total: Duration { state.withLock { $0.total } }
    func reset() { state.withLock { $0 = (nil, .zero) } }

    func saw(_ sql: String) {
        if sql.hasPrefix("BEGIN") {
            state.withLock { $0.began = threadTime() }
        } else if sql.hasPrefix("COMMIT") {
            state.withLock {
                guard let began = $0.began else { return }
                $0.total += threadTime() - began
                $0.began = nil
            }
        }
    }
}

/// Runs a task's jobs on its own queue and adds up their processor time.
private final class MeasuringExecutor: TaskExecutor {
    private let time = Mutex<Duration>(.zero)
    private let queue = DispatchQueue(label: "SearchPerformanceTests", qos: .userInitiated)

    func enqueue(_ job: consuming ExecutorJob) {
        let job = UnownedJob(job)
        queue.async { [self] in
            let start = threadTime()
            job.runSynchronously(on: asUnownedTaskExecutor())
            let spent = threadTime() - start
            time.withLock { $0 += spent }
        }
    }

    /// The time since the last call. A task's last job can resume its caller before that job's
    /// time is added, so this waits its turn on the queue.
    func takeTime() async -> Duration {
        await withCheckedContinuation { continuation in
            queue.async { [self] in
                continuation.resume(returning: time.withLock { total in
                    defer { total = .zero }
                    return total
                })
            }
        }
    }
}
