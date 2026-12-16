// The catalog refresher (change add-ios-catalog-and-collection, Decisions 7 to 10): which
// prints it asks Scryfall for and when, how it backs off, what it writes to
// catalog_print_overlay and catalog_refresh_runs, and that it never changes a copy. Every
// request goes to a stub transport, every wait to a test clock, and the network is a stub.
import Foundation
import GRDB
import Synchronization
import Testing
@testable import GrimoireData

@Suite(.timeLimit(.minutes(1)))
struct CatalogRefresherTests {
    typealias Clock = RateLimiterTests.TestClock
    static let hour: TimeInterval = 3_600
    static let day: TimeInterval = 86_400

    // MARK: Stubs

    /// A value behind a lock, for closures that record what they saw.
    final class Locked<Value: Sendable>: Sendable {
        private let mutex: Mutex<Value>
        init(_ value: Value) { mutex = Mutex(value) }
        var value: Value {
            get { mutex.withLock { $0 } }
            set { mutex.withLock { $0 = newValue } }
        }
    }

    /// Holds every caller of `wait()` until `open()`; once open, lets callers straight through.
    final class Gate: Sendable {
        private let state = Mutex((open: false, waiting: [CheckedContinuation<Void, Never>]()))
        var waitingCount: Int { state.withLock { $0.waiting.count } }

        func wait() async {
            await withCheckedContinuation { continuation in
                let open = state.withLock { state -> Bool in
                    if !state.open { state.waiting.append(continuation) }
                    return state.open
                }
                if open { continuation.resume() }
            }
        }

        func open() {
            let waiting = state.withLock { state in
                state.open = true
                defer { state.waiting = [] }
                return state.waiting
            }
            waiting.forEach { $0.resume() }
        }
    }

    /// A network whose flags the test sets; `set` tells every listener unless asked not to.
    final class StubNetwork: NetworkStatus {
        private struct State {
            var available: Bool, constrained: Bool
            var listeners: [AsyncStream<Void>.Continuation] = []
        }
        private let state: Mutex<State>

        init(available: Bool = true, constrained: Bool = false) {
            state = Mutex(State(available: available, constrained: constrained))
        }

        var isAvailable: Bool { state.withLock { $0.available } }
        var isConstrained: Bool { state.withLock { $0.constrained } }

        func changes() -> AsyncStream<Void> {
            let (stream, continuation) = AsyncStream<Void>.makeStream()
            state.withLock { $0.listeners.append(continuation) }
            return stream
        }

        func set(available: Bool, constrained: Bool = false, notify: Bool = true) {
            let listeners = state.withLock { state in
                state.available = available
                state.constrained = constrained
                return state.listeners
            }
            if notify { listeners.forEach { $0.yield() } }
        }
    }

    /// An available network, never constrained, whose `isAvailable` read number `heldRead`
    /// (from 0) waits at `gate` until the test opens it.
    final class HeldNetwork: NetworkStatus {
        let gate = Gate()
        private let heldRead: Int
        private let reads = Mutex(0)

        init(holdingRead heldRead: Int) { self.heldRead = heldRead }

        var isAvailable: Bool {
            get async {
                let read = reads.withLock { count in
                    defer { count += 1 }
                    return count
                }
                if read == heldRead { await gate.wait() }
                return true
            }
        }
        var isConstrained: Bool { false }
        func changes() -> AsyncStream<Void> { AsyncStream { _ in } }
    }

    /// Answers each request through `reply` (the call's number from 0 and its ids), keeps every
    /// batch, and holds the calls the test names until it releases them.
    final class StubTransport: ScryfallTransport {
        typealias Reply = @Sendable (_ call: Int, _ ids: [UUID]) async throws -> ScryfallFixtures.Answer
        private struct State {
            var batches: [[UUID]] = []
            var reply: Reply = { _, ids in ScryfallFixtures.list(cards: ids) }
            var holding: Set<Int> = []
            var held: [CheckedContinuation<Void, Never>] = []
        }
        private let state = Mutex(State())

        var batches: [[UUID]] { state.withLock { $0.batches } }
        var sent: [UUID] { batches.flatMap { $0 } }
        var heldCount: Int { state.withLock { $0.held.count } }

        func reply(_ reply: @escaping Reply) { state.withLock { $0.reply = reply } }
        func hold(call: Int) { state.withLock { _ = $0.holding.insert(call) } }

        func release() {
            let held = state.withLock { state in
                defer { state.held = [] }
                return state.held
            }
            held.forEach { $0.resume() }
        }

        func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
            let object = try JSONSerialization.jsonObject(with: request.httpBody ?? Data()) as? [String: Any]
            let ids = ((object?["identifiers"] as? [[String: String]]) ?? []).compactMap { $0["id"].flatMap(UUID.init(uuidString:)) }
            let (call, hold, reply) = state.withLock { state in
                state.batches.append(ids)
                let call = state.batches.count - 1
                return (call, state.holding.contains(call), state.reply)
            }
            if hold { await withCheckedContinuation { gate in state.withLock { $0.held.append(gate) } } }
            let answer = try await reply(call, ids)
            let response = HTTPURLResponse(
                url: request.url!, statusCode: answer.status, httpVersion: "HTTP/1.1", headerFields: answer.headers)!
            return (Data(answer.body.utf8), response)
        }
    }

    struct RunRow: Sendable, Equatable {
        let id: Int64, trigger: String, startedAt: String, finishedAt: String?, outcome: String?
        let requested: Int, updated: Int, notFound: Int
    }

    struct OverlayRow: Sendable, Equatable {
        let status: String, fetchedAt: String
        let values: [String?]   // the three finish flags as text, six prices, and three image fields
    }

    // MARK: Harness

    /// The overlay fixture's catalog and user database, holding one copy of each of the first
    /// `copies` bulk prints (and of `extraPrints`), plus a manual Pokémon copy with no print.
    struct Harness {
        let fixture: OverlayFixture
        let clock = Clock()
        let network: StubNetwork
        let transport = StubTransport()
        let collection: [UUID]

        init(copies: Int = 150, extraPrints: [UUID] = [], available: Bool = true, constrained: Bool = false) async throws {
            fixture = try OverlayFixture()
            network = StubNetwork(available: available, constrained: constrained)
            collection = Array(OverlayFixture.bulk.prefix(copies)) + extraPrints
            let printIDs = collection
            try await fixture.user.writer.write { db in
                for (index, printID) in printIDs.enumerated() {
                    try db.execute(
                        sql: """
                            INSERT INTO copies (id, game, name, set_code, collector_number, catalog_print_id, finish,
                              condition, notes, inserted_at, updated_at)
                            VALUES (?, 'mtg', 'Bulk Pebble', 'TST', ?, ?, 'nonfoil', 'near_mint', ?, '2026-12-01T09:00:00Z',
                              '2026-12-02T09:00:00Z')
                            """,
                        arguments: [String(format: "7c1b2c3d-0000-4000-8000-%012ld", index + 1), "b\(index + 1)",
                                    printID.uuidString.lowercased(), index == 0 ? "first copy" : nil])
                }
                // A second copy of the first print, and a copy with no print.
                if let first = printIDs.first {
                    try db.execute(
                        sql: """
                            INSERT INTO copies (id, game, name, set_code, collector_number, catalog_print_id, finish,
                              condition, notes, inserted_at, updated_at)
                            VALUES ('7c1b2c3d-0000-4000-8000-100000000001', 'mtg', 'Bulk Pebble', 'TST', 'b1', ?, 'foil',
                              'light_played', NULL, '2026-12-01T09:00:00Z', '2026-12-01T09:00:00Z')
                            """,
                        arguments: [first.uuidString.lowercased()])
                }
                try db.execute(sql: """
                    INSERT INTO copies (id, game, name, set_code, collector_number, catalog_print_id, finish, condition,
                      notes, inserted_at, updated_at)
                    VALUES ('7c1b2c3d-0000-4000-8000-100000000002', 'pokemon', 'Invented Sprite', NULL, NULL, NULL,
                      'unknown', 'mint', NULL, '2026-12-01T09:00:00Z', '2026-12-01T09:00:00Z')
                    """)
            }
        }

        func makeRefresher(transport: (any ScryfallTransport)? = nil, network: (any NetworkStatus)? = nil) -> CatalogRefresher {
            let clock = clock
            return CatalogRefresher(
                catalog: EffectiveCatalog(catalog: fixture.catalog, user: fixture.user), user: fixture.user,
                transport: transport ?? self.transport, network: network ?? self.network, appVersion: "1.2.3",
                now: { clock.now() }, sleep: { try await clock.sleep($0) })
        }

        func at(_ offset: TimeInterval) -> String { Timestamp.string(from: Clock.start.addingTimeInterval(offset)) }

        func overlay() async throws -> [UUID: OverlayRow] {
            try await fixture.user.writer.read { db in
                var rows: [UUID: OverlayRow] = [:]
                for row in try Row.fetchAll(db, sql: "SELECT * FROM catalog_print_overlay") {
                    let values: [String?] = [
                        "has_nonfoil", "has_foil", "has_etched", "price_usd", "price_usd_foil", "price_usd_etched",
                        "price_eur", "price_eur_foil", "price_tix", "image_status", "image_front", "image_back",
                    ].map { column -> String? in
                        switch (row[column] as DatabaseValue).storage {
                        case .null: nil
                        case let .int64(value): String(value)
                        case let .double(value): String(value)
                        case let .string(value): value
                        case .blob: "blob"
                        }
                    }
                    rows[UUID(uuidString: row["print_id"])!] = OverlayRow(status: row["status"], fetchedAt: row["fetched_at"], values: values)
                }
                return rows
            }
        }

        func runRows() async throws -> [RunRow] {
            try await fixture.user.writer.read { db in
                try Row.fetchAll(db, sql: "SELECT * FROM catalog_refresh_runs ORDER BY id").map { row in
                    RunRow(id: row["id"], trigger: row["trigger"], startedAt: row["started_at"], finishedAt: row["finished_at"],
                           outcome: row["outcome"], requested: row["requested"], updated: row["updated"], notFound: row["not_found"])
                }
            }
        }

        func copies() async throws -> [[DatabaseValue]] {
            try await fixture.user.writer.read { try tableValues($0, "copies") }
        }

        /// Adds one near-mint nonfoil copy of `printID`; `number` keeps the copy ids apart.
        func addCopy(of printID: UUID, number: Int) async throws {
            try await fixture.user.writer.write { db in
                try db.execute(
                    sql: """
                        INSERT INTO copies (id, game, name, set_code, collector_number, catalog_print_id, finish,
                          condition, notes, inserted_at, updated_at)
                        VALUES (?, 'mtg', 'Bulk Pebble', 'TST', 'added', ?, 'nonfoil', 'near_mint', NULL,
                          '2026-12-03T09:00:00Z', '2026-12-03T09:00:00Z')
                        """,
                    arguments: [String(format: "7c1b2c3d-0000-4000-8000-2%011ld", number), printID.uuidString.lowercased()])
            }
        }

        func addRun(trigger: String = "schedule", startedAt: String, finishedAt: String?, outcome: String?, updated: Int = 0) async throws {
            try await fixture.user.writer.write { db in
                try db.execute(
                    sql: "INSERT INTO catalog_refresh_runs (trigger, started_at, finished_at, outcome, updated) VALUES (?, ?, ?, ?, ?)",
                    arguments: [trigger, startedAt, finishedAt, outcome, updated])
            }
        }
    }

    /// Waits (up to 2 s of real time) until the condition holds.
    private static func until(_ condition: () async -> Bool) async throws {
        let deadline = ContinuousClock.now + .seconds(2)
        while !(await condition()) {
            try #require(ContinuousClock.now < deadline, "condition not met in time")
            try await Task.sleep(for: .milliseconds(2))
        }
    }

    private static func isRunning(_ refresher: CatalogRefresher) async -> Bool {
        if case .running = await refresher.status { return true }
        return false
    }

    /// A summary of a run that started at the clock's start.
    private static func summary(
        _ trigger: RefreshTrigger, _ outcome: RefreshOutcome, requested: Int, updated: Int, notFound: Int = 0,
        batches: Int, startedAt: Date = Clock.start, finishedAt: Date
    ) -> RefreshRunSummary {
        RefreshRunSummary(trigger: trigger, outcome: outcome, requested: requested, updated: updated, notFound: notFound,
                          batches: batches, startedAt: startedAt, finishedAt: finishedAt)
    }

    // MARK: Listeners

    @Test func droppingTheRefresherEndsItsListenerStreams() async throws {
        let harness = try await Harness()
        var refresher: CatalogRefresher? = harness.makeRefresher()
        let runs = await refresher!.completedRuns()
        let statuses = await refresher!.statusUpdates()
        let runsEnded = Locked(false)
        let statusesEnded = Locked(false)
        let runsLoop = Task {
            for await _ in runs {}
            runsEnded.value = true
        }
        let statusLoop = Task {
            for await _ in statuses {}
            statusesEnded.value = true
        }
        refresher = nil
        try await Self.until { runsEnded.value && statusesEnded.value }
        runsLoop.cancel()
        statusLoop.cancel()
    }

    // MARK: A collection run

    @Test func activationSendsTwoBatchesOf75WritesEachBatchAndCompletes() async throws {
        let harness = try await Harness()
        let overlayBeforeSecondBatch = Locked<Int?>(nil)
        let user = harness.fixture.user
        harness.transport.reply { call, ids in
            if call == 1 {
                overlayBeforeSecondBatch.value = try await user.writer.read {
                    try Int.fetchOne($0, sql: "SELECT count(*) FROM catalog_print_overlay")
                }
            }
            return ScryfallFixtures.list(cards: ids, usd: "1.40")
        }
        let copiesBefore = try await harness.copies()
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()

        await refresher.appBecameActive()
        let summary = try #require(await runs.next())

        #expect(summary == Self.summary(.schedule, .completed, requested: 150, updated: 150, batches: 2, finishedAt: harness.clock.now()))
        #expect(harness.transport.batches.map(\.count) == [75, 75])
        #expect(Set(harness.transport.sent) == Set(harness.collection))
        #expect(harness.transport.sent.count == 150)
        #expect(overlayBeforeSecondBatch.value == 75)
        #expect(harness.clock.sleeps == [.milliseconds(600)])

        let overlay = try await harness.overlay()
        #expect(Set(overlay.keys) == Set(harness.collection))
        let row = try #require(overlay[harness.collection[0]])
        #expect(row.status == "present" && row.fetchedAt == harness.at(0))
        #expect(row.values == ["1", "0", "0", "1.40", nil, nil, nil, nil, nil, "highres_scan",
                               "https://cards.scryfall.io/normal/front/\(harness.collection[0].uuidString.lowercased()).jpg?1", nil])
        let effective = try #require(try await EffectiveCatalog(catalog: harness.fixture.catalog, user: user).print(id: harness.collection[0]))
        #expect(effective.prices.usd == Decimal(string: "1.40"))
        #expect(effective.refreshState == .refreshed(at: Clock.start))

        #expect(try await harness.runRows() == [
            RunRow(id: 1, trigger: "schedule", startedAt: harness.at(0), finishedAt: harness.at(0.6), outcome: "completed",
                   requested: 150, updated: 150, notFound: 0),
        ])
        #expect(try await harness.copies() == copiesBefore)
    }

    @Test func aPrintIsFetchedAtMostOnceIn24Hours() async throws {
        let harness = try await Harness()
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        _ = try #require(await runs.next())

        harness.clock.advance(.seconds(3 * Self.hour))
        await refresher.appBecameActive()
        #expect(!(await Self.isRunning(refresher)))
        #expect(harness.transport.batches.count == 2)
        #expect(await refresher.refreshNow() == nil)

        harness.clock.advance(.seconds(22 * Self.hour))   // 25 hours after the first run
        await refresher.appBecameActive()
        let second = try #require(await runs.next())
        #expect(second.outcome == .completed && second.requested == 150 && second.batches == 2)
        #expect(harness.transport.batches.map(\.count) == [75, 75, 75, 75])
        #expect(try await harness.runRows().count == 2)
    }

    @Test func neverFetchedPrintsGoFirstThenTheOldestFetched() async throws {
        let harness = try await Harness()
        // Prints 0 to 99 were fetched 2 days ago, each a minute older than the one before;
        // prints 100 to 149 were never fetched.
        for index in 0..<100 {
            try await harness.fixture.addPresent(
                harness.collection[index], fetchedAt: harness.at(-2 * Self.day - Double(index) * 60),
                finishes: (nonfoil: 1, foil: 0, etched: 0), prices: ["0.10", nil, nil, nil, nil, nil])
        }
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        _ = try #require(await runs.next())

        let expected = Array(harness.collection[100..<150]) + harness.collection[0..<100].reversed()
        #expect(harness.transport.batches == [Array(expected[0..<75]), Array(expected[75..<150])])
    }

    @Test func aViewDuringARunJoinsItsNextBatchAtTheFront() async throws {
        let harness = try await Harness()
        harness.transport.hold(call: 0)
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        try await Self.until { harness.transport.heldCount == 1 }

        // Three prints outside the collection, and one still waiting in the second batch.
        let viewed: Set<UUID> = [OverlayFixture.bulk[150], OverlayFixture.bulk[151], OverlayFixture.bulk[152], harness.collection[149]]
        await refresher.refresh(printIDs: viewed, trigger: .view)
        #expect(await refresher.status == .running(done: 0, total: 153))
        harness.transport.release()
        let summary = try #require(await runs.next())

        #expect(summary.trigger == .schedule && summary.outcome == .completed)
        #expect(summary.requested == 153 && summary.updated == 153 && summary.batches == 3)
        let batches = harness.transport.batches
        #expect(batches.map(\.count) == [75, 75, 3])
        #expect(Set(batches[1].prefix(4)) == viewed)
        #expect(Set(batches.flatMap { $0 }).count == 153)
    }

    @Test func aViewWhileTheRunReadsTheNetworkJoinsTheNextBatchAndNothingIsSentTwice() async throws {
        let harness = try await Harness()
        // Read 0 is the activation's and read 1 the first batch's; read 2, before the second batch, waits.
        let network = HeldNetwork(holdingRead: 2)
        let refresher = harness.makeRefresher(network: network)
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        try await Self.until { network.gate.waitingCount == 1 }

        let viewed: Set<UUID> = [OverlayFixture.bulk[150], OverlayFixture.bulk[151], OverlayFixture.bulk[152]]
        await refresher.refresh(printIDs: viewed, trigger: .view)
        network.gate.open()
        let summary = try #require(await runs.next())

        let batches = harness.transport.batches
        #expect(batches.map(\.count) == [75, 75, 3])
        #expect(Set(batches[1].prefix(3)) == viewed)
        let sent = harness.transport.sent
        #expect(sent.count == Set(sent).count)
        #expect(Set(sent) == Set(harness.collection).union(viewed))
        #expect(summary.outcome == .completed && summary.requested == sent.count && summary.batches == 3)
    }

    @Test func aViewWhoseNetworkReadOutlastsARunSendsOnlyWhatIsStillDue() async throws {
        let harness = try await Harness()
        // Read 0, the view's, waits; the Refresh Now run's reads pass.
        let network = HeldNetwork(holdingRead: 0)
        let refresher = harness.makeRefresher(network: network)
        let viewed = Set(harness.collection.prefix(3))
        let view = Task { await refresher.refresh(printIDs: viewed, trigger: .view) }
        try await Self.until { network.gate.waitingCount == 1 }

        let manual = try #require(await refresher.refreshNow())
        #expect(manual.requested == 150)
        network.gate.open()
        await view.value

        #expect(!(await Self.isRunning(refresher)))
        #expect(harness.transport.batches.count == 2)
        #expect(try await harness.runRows().map(\.trigger) == ["manual"])
    }

    @Test func aRefreshNowWhoseNetworkReadOutlastsAViewRunSendsOnlyWhatIsStillDue() async throws {
        let harness = try await Harness()
        // Read 0, Refresh Now's, waits; the view run's reads pass.
        let network = HeldNetwork(holdingRead: 0)
        let refresher = harness.makeRefresher(network: network)
        var runs = await refresher.completedRuns().makeAsyncIterator()
        let manual = Task { await refresher.refreshNow() }
        try await Self.until { network.gate.waitingCount == 1 }

        let viewed = Set(harness.collection.prefix(3))
        await refresher.refresh(printIDs: viewed, trigger: .view)
        let viewRun = try #require(await runs.next())
        #expect(viewRun.trigger == .view && viewRun.requested == 3)
        network.gate.open()
        let summary = try #require(await manual.value)

        #expect(summary.trigger == .manual && summary.requested == 147)
        #expect(harness.transport.batches.map(\.count) == [3, 75, 72])
        let sent = harness.transport.sent
        #expect(sent.count == Set(sent).count)
        #expect(Set(sent) == Set(harness.collection))
    }

    // MARK: Looking at the collection

    @Test func lookingAtTheCollectionAfterAnAddMakesTheNewPrintDueAndSendsNothing() async throws {
        let harness = try await Harness(copies: 3)
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        let first = try #require(await runs.next())
        let idle = RefreshStatus.idle(lastCompleted: first.finishedAt, updated: 3, nextDue: Clock.start.addingTimeInterval(Self.day))
        #expect(await refresher.status == idle)

        try await harness.addCopy(of: OverlayFixture.bulk[200], number: 1)
        await refresher.lookAtCollection()

        #expect(await refresher.status == .idle(lastCompleted: first.finishedAt, updated: 3, nextDue: Clock.start))
        #expect(harness.transport.batches.count == 1)
        #expect(try await harness.runRows().count == 1)
    }

    @Test func lookingAtANewCollectionTurnsNeverRefreshedIntoDueAndPublishesIt() async throws {
        let harness = try await Harness(copies: 0)
        let refresher = harness.makeRefresher()
        let statuses = await refresher.statusUpdates()
        let published = Locked<[RefreshStatus]>([])
        let listener = Task { for await status in statuses { published.value.append(status) } }
        await refresher.lookAtCollection()
        #expect(await refresher.status == .neverRefreshed)

        try await harness.addCopy(of: OverlayFixture.bulk[200], number: 1)
        await refresher.lookAtCollection()

        let due = RefreshStatus.idle(lastCompleted: nil, updated: 0, nextDue: Clock.start)
        #expect(await refresher.status == due)
        try await Self.until { published.value.last == due }
        listener.cancel()
        #expect(harness.transport.batches.isEmpty)
        #expect(try await harness.runRows().isEmpty)
    }

    @Test func lookingAtTheCollectionDuringARunOrTheBackOffHourChangesNothing() async throws {
        // During a run: the added print does not join it.
        let harness = try await Harness(copies: 3)
        harness.transport.hold(call: 0)
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        try await Self.until { harness.transport.heldCount == 1 }
        try await harness.addCopy(of: OverlayFixture.bulk[200], number: 1)
        await refresher.lookAtCollection()
        #expect(await refresher.status == .running(done: 0, total: 3))
        harness.transport.release()
        _ = try #require(await runs.next())
        #expect(harness.transport.batches.map(\.count) == [3])

        // During the back-off hour: the new print's due time is not taken up.
        let backingOff = try await Harness(copies: 0)
        try await backingOff.addRun(startedAt: backingOff.at(-60), finishedAt: backingOff.at(-30), outcome: "rate_limited")
        let waiting = backingOff.makeRefresher()
        let until = Clock.start.addingTimeInterval(Self.hour - 30)
        #expect(await waiting.status == .backingOff(until: until, rateLimited: true))
        try await backingOff.addCopy(of: OverlayFixture.bulk[200], number: 1)
        await waiting.lookAtCollection()
        #expect(await waiting.status == .backingOff(until: until, rateLimited: true))
        backingOff.clock.advance(.seconds(Self.hour))
        #expect(await waiting.status == .neverRefreshed)
        #expect(backingOff.transport.batches.isEmpty)
    }

    @Test func aViewOfPrintsFetchedAnHourAgoSendsNothing() async throws {
        let harness = try await Harness()
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        _ = try #require(await runs.next())

        harness.clock.advance(.seconds(Self.hour))
        await refresher.refresh(printIDs: Set(harness.collection.prefix(3)), trigger: .view)
        #expect(!(await Self.isRunning(refresher)))
        #expect(harness.transport.batches.count == 2)
        #expect(try await harness.runRows().count == 1)
    }

    @Test func aViewOfUnfetchedPrintsStartsAViewRun() async throws {
        let harness = try await Harness(copies: 0)
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        let viewed = Set(OverlayFixture.bulk[200..<203])
        await refresher.refresh(printIDs: viewed, trigger: .view)
        let summary = try #require(await runs.next())
        #expect(summary == Self.summary(.view, .completed, requested: 3, updated: 3, batches: 1, finishedAt: Clock.start))
        #expect(harness.transport.batches.map(Set.init) == [viewed])
        #expect(try await harness.runRows().map(\.trigger) == ["view"])
    }

    // MARK: Not found

    @Test func notFoundWritesMissingRowsChangesNoCopyAndIsDueAgainAfter7Days() async throws {
        let harness = try await Harness()
        let gone = Array(harness.collection.prefix(2))
        harness.transport.reply { _, ids in
            ScryfallFixtures.list(cards: ids.filter { !gone.contains($0) }, notFound: ids.filter { gone.contains($0) })
        }
        let copiesBefore = try await harness.copies()
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        let summary = try #require(await runs.next())

        #expect(summary.notFound == 2 && summary.updated == 148 && summary.requested == 150)
        let overlay = try await harness.overlay()
        for id in gone {
            #expect(overlay[id] == OverlayRow(status: "missing", fetchedAt: harness.at(0), values: Array(repeating: nil, count: 12)))
        }
        #expect(try await harness.runRows().first?.notFound == 2)
        #expect(try await harness.copies() == copiesBefore)
        let effective = try #require(try await EffectiveCatalog(catalog: harness.fixture.catalog, user: harness.fixture.user).print(id: gone[0]))
        #expect(effective.prices.usd == Decimal(string: "0.01"))
        #expect(effective.refreshState == .missingOnScryfall(checkedAt: Clock.start))

        harness.clock.advance(.seconds(25 * Self.hour))
        await refresher.appBecameActive()
        _ = try #require(await runs.next())
        #expect(harness.transport.batches.count == 4)
        #expect(Set(harness.transport.batches[2...].joined()) == Set(harness.collection.dropFirst(2)))

        harness.clock.advance(.seconds(6 * Self.day - 2 * Self.hour))   // 6 days 23 hours after the first run
        await refresher.appBecameActive()
        _ = try #require(await runs.next())
        #expect(Set(harness.transport.batches[4...].joined()) == Set(harness.collection.dropFirst(2)))

        let sentBefore = harness.transport.batches.count
        harness.clock.advance(.seconds(2 * Self.hour))   // 7 days and an hour after the first run
        await refresher.appBecameActive()
        _ = try #require(await runs.next())
        #expect(Set(harness.transport.batches[sentBefore...].joined()) == Set(gone))
        #expect(try await harness.copies() == copiesBefore)
    }

    // MARK: Back-off

    @Test func a429WaitsItsRetryAfterRetriesOnceThenEndsRateLimitedKeepingEarlierBatches() async throws {
        let harness = try await Harness()
        harness.transport.reply { call, ids in call == 0 ? ScryfallFixtures.list(cards: ids) : ScryfallFixtures.rateLimited }
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        let summary = try #require(await runs.next())

        #expect(summary == Self.summary(.schedule, .rateLimited, requested: 150, updated: 75, batches: 2, finishedAt: harness.clock.now()))
        #expect(harness.clock.sleeps == [.milliseconds(600), .seconds(5)])
        let batches = harness.transport.batches
        #expect(batches.count == 3 && batches[1] == batches[2])
        #expect(try await harness.overlay().count == 75)
        #expect(try await harness.runRows().last?.outcome == "rate_limited")
        let finished = harness.clock.now()
        #expect(await refresher.status == .backingOff(until: finished.addingTimeInterval(Self.hour), rateLimited: true))

        harness.clock.advance(.seconds(30 * 60))
        await refresher.appBecameActive()
        #expect(harness.transport.batches.count == 3)
        #expect(!(await Self.isRunning(refresher)))
    }

    @Test func a429ThenAnAnswerCompletes() async throws {
        let harness = try await Harness()
        harness.transport.reply { call, ids in call == 0 ? ScryfallFixtures.rateLimited : ScryfallFixtures.list(cards: ids) }
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        let summary = try #require(await runs.next())
        #expect(summary.outcome == .completed && summary.updated == 150 && summary.batches == 2)
        #expect(harness.clock.sleeps == [.seconds(5), .milliseconds(600)])
        #expect(harness.transport.batches.map(\.count) == [75, 75, 75])
    }

    @Test func a503RetriesAfter2And4And8SecondsThenEndsFailed() async throws {
        let harness = try await Harness(copies: 10)
        harness.transport.reply { _, _ in ScryfallFixtures.serverError }
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        let summary = try #require(await runs.next())

        #expect(summary == Self.summary(.schedule, .failed, requested: 10, updated: 0, batches: 1, finishedAt: Clock.start.addingTimeInterval(14)))
        #expect(harness.transport.batches.count == 4)
        #expect(harness.clock.sleeps == [.seconds(2), .seconds(4), .seconds(8)])
        #expect(await refresher.status == .backingOff(until: Clock.start.addingTimeInterval(14 + Self.hour), rateLimited: false))
    }

    @Test func aConnectionErrorThenAnAnswerCompletes() async throws {
        let harness = try await Harness(copies: 10)
        harness.transport.reply { call, ids in
            if call < 2 { throw URLError(.timedOut) }
            return ScryfallFixtures.list(cards: ids)
        }
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        let summary = try #require(await runs.next())
        #expect(summary.outcome == .completed && summary.updated == 10 && summary.batches == 1)
        #expect(harness.clock.sleeps == [.seconds(2), .seconds(4)])
    }

    @Test func aBodyThatIsNotJSONEndsFailedWithoutRetry() async throws {
        let harness = try await Harness(copies: 10)
        harness.transport.reply { _, _ in ScryfallFixtures.notJSON }
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        let summary = try #require(await runs.next())
        #expect(summary.outcome == .failed && summary.updated == 0)
        #expect(harness.transport.batches.count == 1)
        #expect(harness.clock.sleeps.isEmpty)
        #expect(try await harness.overlay().isEmpty)
    }

    enum BackOffCause: String, CaseIterable, Sendable { case rateLimited, failed }

    @Test(arguments: BackOffCause.allCases, [RefreshTrigger.schedule, .manual, .view])
    func theBackOffHourCoversEveryTriggerThenEachWorksAgain(cause: BackOffCause, trigger: RefreshTrigger) async throws {
        let harness = try await Harness(copies: 10)
        harness.transport.reply { _, _ in
            cause == .rateLimited ? ScryfallFixtures.rateLimited : ScryfallFixtures.Answer(status: 400, headers: [:], body: "{}")
        }
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        let ended = try #require(await runs.next())
        #expect(ended.outcome == (cause == .rateLimited ? .rateLimited : .failed))
        let until = ended.finishedAt.addingTimeInterval(Self.hour)
        let sentBefore = harness.transport.batches.count
        harness.transport.reply { _, ids in ScryfallFixtures.list(cards: ids) }

        harness.clock.advance(.seconds(10 * 60))
        await refresher.refresh(printIDs: Set(harness.collection.prefix(2)), trigger: .view)
        #expect(await refresher.refreshNow() == nil)
        await refresher.appBecameActive()
        #expect(harness.transport.batches.count == sentBefore)
        #expect(await refresher.status == .backingOff(until: until, rateLimited: cause == .rateLimited))
        #expect(try await harness.runRows().count == 1)

        harness.clock.advance(.seconds(Self.hour))
        let summary: RefreshRunSummary?
        switch trigger {
        case .schedule:
            await refresher.appBecameActive()
            summary = await runs.next()
        case .manual:
            summary = await refresher.refreshNow()
        case .view:
            await refresher.refresh(printIDs: Set(harness.collection.prefix(2)), trigger: .view)
            summary = await runs.next()
        }
        #expect(summary?.trigger == trigger)
        #expect(summary?.outcome == .completed)
        #expect(summary?.requested == (trigger == .view ? 2 : 10))
    }

    @Test(arguments: [("rate_limited", true), ("failed", true), ("completed", false), ("offline", false), ("interrupted", false)])
    func aNewRefresherBacksOffFromTheNewestFinishedRun(outcome: String, backsOff: Bool) async throws {
        let harness = try await Harness(copies: 10)
        try await harness.addRun(startedAt: harness.at(-3 * Self.hour), finishedAt: harness.at(-2 * Self.hour), outcome: "completed", updated: 4)
        try await harness.addRun(startedAt: harness.at(-31 * 60), finishedAt: harness.at(-30 * 60), outcome: outcome)
        let refresher = harness.makeRefresher()

        if backsOff {
            let until = Clock.start.addingTimeInterval(30 * 60)
            #expect(await refresher.status == .backingOff(until: until, rateLimited: outcome == "rate_limited"))
            #expect(await refresher.refreshNow() == nil)
            await refresher.refresh(printIDs: Set(harness.collection.prefix(2)), trigger: .view)
            await refresher.appBecameActive()
            #expect(harness.transport.batches.isEmpty)
            #expect(try await harness.runRows().count == 2)
        } else {
            // The newest completed row: the one 30 minutes ago when it completed, else the older one.
            let completed = outcome == "completed"
            #expect(await refresher.status == .idle(
                lastCompleted: Clock.start.addingTimeInterval(completed ? -30 * 60 : -2 * Self.hour), updated: completed ? 0 : 4, nextDue: nil))
            var runs = await refresher.completedRuns().makeAsyncIterator()
            await refresher.refresh(printIDs: Set(harness.collection.prefix(2)), trigger: .view)
            #expect(try #require(await runs.next()).requested == 2)
        }
    }

    // MARK: Stopping

    @Test func losingTheNetworkMidRunEndsOfflineKeepingEarlierBatchesAndItsReturnResumes() async throws {
        let harness = try await Harness()
        let network = harness.network
        harness.transport.reply { call, ids in
            if call == 0 { network.set(available: false, notify: false) }
            return ScryfallFixtures.list(cards: ids)
        }
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        let offline = try #require(await runs.next())

        #expect(offline == Self.summary(.schedule, .offline, requested: 75, updated: 75, batches: 1, finishedAt: Clock.start))
        #expect(try await harness.overlay().count == 75)
        #expect(await refresher.status == .waitingForNetwork)
        #expect(try await harness.runRows().last?.outcome == "offline")

        network.set(available: true)
        let resumed = try #require(await runs.next())
        #expect(resumed.trigger == .schedule && resumed.outcome == .completed && resumed.requested == 75)
        #expect(Set(harness.transport.batches[1]) == Set(harness.collection).subtracting(harness.transport.batches[0]))
        #expect(try await harness.overlay().count == 150)
    }

    @Test func aNetworkLossNoticeStopsTheRunAndDropsTheBatchInFlight() async throws {
        let harness = try await Harness()
        harness.transport.hold(call: 1)
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        try await Self.until { harness.transport.heldCount == 1 }

        harness.network.set(available: false)
        try await Self.until { await refresher.isStopping }
        // The network returns while the run is still stopping: a schedule run follows it.
        harness.network.set(available: true)
        try await Self.until { await refresher.resumesScheduleAfterRun }
        harness.transport.release()
        let summary = try #require(await runs.next())
        #expect(summary.outcome == .offline && summary.updated == 75 && summary.batches == 2)
        let resumed = try #require(await runs.next())
        #expect(resumed.trigger == .schedule && resumed.outcome == .completed && resumed.requested == 75)
        #expect(try await harness.overlay().count == 150)
    }

    @Test func enteringTheBackgroundEndsTheRunInterruptedAndTheNextActivationSendsOnlyWhatIsStillDue() async throws {
        let harness = try await Harness()
        harness.transport.hold(call: 1)
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        try await Self.until { harness.transport.heldCount == 1 }

        await refresher.appEnteredBackground()
        harness.transport.release()
        let interrupted = try #require(await runs.next())
        #expect(interrupted.outcome == .interrupted && interrupted.updated == 75 && interrupted.batches == 2)
        #expect(try await harness.runRows().last?.outcome == "interrupted")
        #expect(try await harness.overlay().count == 75)

        await refresher.appBecameActive()
        let resumed = try #require(await runs.next())
        #expect(resumed.requested == 75 && resumed.outcome == .completed)
        #expect(Set(harness.transport.batches[2]) == Set(harness.collection).subtracting(harness.transport.batches[0]))
    }

    @Test func theRunABackgroundStoppedAnswersItsSummaryOnceItEnds() async throws {
        let harness = try await Harness()
        harness.transport.hold(call: 1)
        let refresher = harness.makeRefresher()
        #expect(await refresher.stoppedRun() == nil)          // no background yet
        await refresher.appEnteredBackground()
        #expect(await refresher.stoppedRun() == nil)          // a background with no run in progress
        await refresher.appBecameActive()
        try await Self.until { harness.transport.heldCount == 1 }

        await refresher.appEnteredBackground()
        let stopped = Task { await refresher.stoppedRun() }
        harness.transport.release()
        let summary = try #require(await stopped.value)
        #expect(summary.trigger == .schedule && summary.outcome == .interrupted && summary.batches == 2)
        #expect(try await harness.runRows().last?.outcome == "interrupted")
        #expect(await refresher.stoppedRun() == summary)      // still answers after the run ended
    }

    @Test func anActivationWhileARunIsStoppingStartsAScheduleRunWhenItEnds() async throws {
        let harness = try await Harness()
        harness.transport.hold(call: 1)
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        try await Self.until { harness.transport.heldCount == 1 }

        await refresher.appEnteredBackground()
        await refresher.appBecameActive()
        #expect(await refresher.resumesScheduleAfterRun)
        harness.transport.release()
        let interrupted = try #require(await runs.next())
        #expect(interrupted.outcome == .interrupted && interrupted.updated == 75)
        let resumed = try #require(await runs.next())
        #expect(resumed.trigger == .schedule && resumed.outcome == .completed && resumed.requested == 75)
        #expect(try await harness.overlay().count == 150)
    }

    @Test func aViewArrivingWhileARunFinishesIsSentInAFollowUpViewRun() async throws {
        let harness = try await Harness(copies: 10)
        let refresher = harness.makeRefresher()
        let gate = Gate()
        await refresher.setBeforeFinishWrite { await gate.wait() }
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        try await Self.until { gate.waitingCount == 1 }

        let late = Set(OverlayFixture.bulk[300..<303])
        await refresher.refresh(printIDs: late, trigger: .view)
        gate.open()
        let first = try #require(await runs.next())
        #expect(first.trigger == .schedule && first.requested == 10)
        let followUp = try #require(await runs.next())
        #expect(followUp.trigger == .view && followUp.outcome == .completed && followUp.requested == 3)
        #expect(harness.transport.batches.map(Set.init) == [Set(harness.collection), late])
    }

    @Test func afterTheAppLeavesTheForegroundAViewOrRefreshNowStartsNothing() async throws {
        let harness = try await Harness(copies: 10)
        let refresher = harness.makeRefresher()
        await refresher.appEnteredBackground()
        await refresher.refresh(printIDs: [OverlayFixture.bulk[300]], trigger: .view)
        #expect(await refresher.refreshNow() == nil)
        #expect(harness.transport.batches.isEmpty)
        #expect(try await harness.runRows().isEmpty)

        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        #expect(try #require(await runs.next()).requested == 10)
    }

    @Test func theEndOfTheBackOffHourIsPublished() async throws {
        let harness = try await Harness(copies: 10)
        harness.transport.reply { _, _ in ScryfallFixtures.Answer(status: 400, headers: [:], body: "{}") }
        let refresher = harness.makeRefresher()
        let statuses = Locked<[RefreshStatus]>([])
        let updates = await refresher.statusUpdates()
        let listener = Task { for await status in updates { statuses.value.append(status) } }
        defer { listener.cancel() }
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        let failed = try #require(await runs.next())
        #expect(failed.outcome == .failed)
        try await Self.until { statuses.value.last == .backingOff(until: failed.finishedAt.addingTimeInterval(Self.hour), rateLimited: false) }
        try await Self.until { harness.clock.parkedCount == 1 }

        harness.clock.advance(.seconds(Self.hour - 1))
        #expect(harness.clock.parkedCount == 1)
        harness.clock.advance(.seconds(1))
        try await Self.until { statuses.value.last == .idle(lastCompleted: nil, updated: 0, nextDue: Clock.start) }
    }

    @Test func theEndOfABackOffHourDerivedAtLaunchIsPublished() async throws {
        let harness = try await Harness(copies: 10)
        try await harness.addRun(startedAt: harness.at(-31 * 60), finishedAt: harness.at(-30 * 60), outcome: "rate_limited")
        let refresher = harness.makeRefresher()
        let statuses = Locked<[RefreshStatus]>([])
        let updates = await refresher.statusUpdates()
        let listener = Task { for await status in updates { statuses.value.append(status) } }
        defer { listener.cancel() }
        try await Self.until { statuses.value == [.backingOff(until: Clock.start.addingTimeInterval(30 * 60), rateLimited: true)] }
        try await Self.until { harness.clock.parkedCount == 1 }
        harness.clock.advance(.seconds(30 * 60))
        try await Self.until { statuses.value.last == .neverRefreshed }
    }

    @Test func lowDataModeSkipsTheScheduleButNotAViewOrRefreshNow() async throws {
        let harness = try await Harness(constrained: true)
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        #expect(!(await Self.isRunning(refresher)))
        #expect(harness.transport.batches.isEmpty)
        // The skipped schedule still looked at the collection, so the status shows prints due now.
        #expect(await refresher.status == .idle(lastCompleted: nil, updated: 0, nextDue: Clock.start))

        await refresher.refresh(printIDs: Set(harness.collection.prefix(3)), trigger: .view)
        let view = try #require(await runs.next())
        #expect(view.trigger == .view && view.requested == 3)

        let manual = try #require(await refresher.refreshNow())
        #expect(manual.trigger == .manual && manual.requested == 147)
    }

    @Test func refreshNowRunsTheDuePrintsAndReturnsNilWhenNothingIsDue() async throws {
        let empty = try await Harness(copies: 0)
        #expect(await empty.makeRefresher().refreshNow() == nil)
        #expect(empty.transport.batches.isEmpty)
        #expect(try await empty.runRows().isEmpty)

        let harness = try await Harness(copies: 10)
        let refresher = harness.makeRefresher()
        let summary = try #require(await refresher.refreshNow())
        #expect(summary == Self.summary(.manual, .completed, requested: 10, updated: 10, batches: 1, finishedAt: Clock.start))
        #expect(await refresher.refreshNow() == nil)
        #expect(harness.transport.batches.count == 1)
    }

    // MARK: Prints the catalog lacks

    @Test func aPrintTheCatalogLacksIsNeverRequested() async throws {
        let harness = try await Harness(extraPrints: [OverlayFixture.absent])
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        #expect(try #require(await runs.next()).requested == 150)

        await refresher.refresh(printIDs: [OverlayFixture.absent], trigger: .view)
        harness.clock.advance(.seconds(Self.hour))
        await refresher.appBecameActive()
        #expect(await refresher.refreshNow() == nil)
        await refresher.refresh(printIDs: [OverlayFixture.absent, harness.collection[0]], trigger: .manual)
        #expect(!(await Self.isRunning(refresher)))
        #expect(!harness.transport.sent.contains(OverlayFixture.absent))
        #expect(harness.transport.batches.count == 2)
        #expect(try await harness.runRows().count == 1)

        let onlyAbsent = try await Harness(copies: 0, extraPrints: [OverlayFixture.absent])
        let second = onlyAbsent.makeRefresher()
        await second.appBecameActive()
        #expect(await second.refreshNow() == nil)
        await second.refresh(printIDs: [OverlayFixture.absent], trigger: .view)
        #expect(onlyAbsent.transport.batches.isEmpty)
        #expect(try await onlyAbsent.runRows().isEmpty)
    }

    // MARK: Run rows and the overlay at a run's start

    @Test func anUnfinishedRunRowAtLaunchIsFinishedInterruptedWithNoSummary() async throws {
        let harness = try await Harness(copies: 10)
        try await harness.addRun(startedAt: harness.at(-Self.hour), finishedAt: nil, outcome: nil)
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()

        #expect(try await harness.runRows() == [
            RunRow(id: 1, trigger: "schedule", startedAt: harness.at(-Self.hour), finishedAt: harness.at(0), outcome: "interrupted",
                   requested: 0, updated: 0, notFound: 0),
        ])
        #expect(await refresher.status == .neverRefreshed)
        await refresher.appBecameActive()
        let first = try #require(await runs.next())
        #expect(first.outcome == .completed && first.requested == 10)
    }

    @Test func aViewWhileTheNetworkIsUnavailableStartsNoRun() async throws {
        let harness = try await Harness(copies: 10, available: false)
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.refresh(printIDs: Set(harness.collection.prefix(2)), trigger: .view)
        #expect(await refresher.status == .waitingForNetwork)
        #expect(try await harness.runRows().isEmpty)
        #expect(harness.transport.batches.isEmpty)
        #expect(await refresher.refreshNow() == nil)

        // The network returns while the app is not active: nothing resumes until activation,
        // and the first summary is that run's.
        harness.network.set(available: true)
        await refresher.appBecameActive()
        let first = try #require(await runs.next())
        #expect(first.trigger == .schedule && first.requested == 10)
    }

    @Test func runRowsBeyondThe100NewestAreDeleted() async throws {
        let harness = try await Harness(copies: 10)
        for index in 0..<105 {
            let started = harness.at(-Self.day - Double(105 - index) * 60)
            try await harness.addRun(startedAt: started, finishedAt: started, outcome: "completed")
        }
        let refresher = harness.makeRefresher()
        _ = try #require(await refresher.refreshNow())
        let rows = try await harness.runRows()
        #expect(rows.count == 100)
        #expect(rows.first?.id == 7 && rows.last?.id == 106)
        #expect(rows.last?.trigger == "manual")
    }

    @Test func overlayRowsOlderThanTheSourceDateOrForPrintsTheCatalogLacksAreDeletedAtARunsStart() async throws {
        let harness = try await Harness(copies: 10)
        let fixture = harness.fixture
        try await fixture.addPresent(OverlayFixture.priced, fetchedAt: "2026-11-20T00:00:00Z", finishes: (nonfoil: 1, foil: 1, etched: 0))
        try await fixture.addMissing(OverlayFixture.absent, fetchedAt: harness.at(-Self.hour))
        try await fixture.addPresent(OverlayFixture.etchedOnly, fetchedAt: harness.at(-Self.hour), finishes: (nonfoil: 0, foil: 0, etched: 1))
        // Fetched exactly at the source date: not older, so kept (and, not later, never applied).
        try await fixture.addPresent(OverlayFixture.foilOnly, fetchedAt: OverlayFixture.sourceUpdatedAt, finishes: (nonfoil: 0, foil: 1, etched: 0))

        let refresher = harness.makeRefresher()
        #expect(try await harness.overlay().count == 4)   // making the refresher purges nothing

        harness.transport.hold(call: 0)
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        try await Self.until { harness.transport.heldCount == 1 }
        let overlay = try await harness.overlay()
        #expect(Set(overlay.keys) == [OverlayFixture.etchedOnly, OverlayFixture.foilOnly])
        harness.transport.release()
        #expect(try #require(await runs.next()).requested == 10)
        #expect(try await harness.overlay().count == 12)
    }

    @Test func thePurgeAndEachBatchWriteNotifyOverlayObservers() async throws {
        // catalog_print_overlay is a WITHOUT ROWID table, whose changes SQLite's update hook does
        // not report to GRDB, so the refresher notifies observers itself; CollectionService.changes()
        // relies on it to rebuild the snapshot after refreshed prices arrive.
        let harness = try await Harness()
        let commits = Locked(0)
        let cancellable = DatabaseRegionObservation(tracking: Table("catalog_print_overlay")).start(
            in: harness.fixture.user.writer, onError: { _ in }, onChange: { _ in commits.value += 1 })
        defer { cancellable.cancel() }
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        await refresher.appBecameActive()
        #expect(try #require(await runs.next()).batches == 2)
        // The purge at the run's start, then the two batches.
        #expect(commits.value == 3)
    }

    // MARK: Status and summaries

    @Test func statusUpdatesReportRunningPerBatchAndCompletedRunsYieldEachSummary() async throws {
        let harness = try await Harness()
        let refresher = harness.makeRefresher()
        var runs = await refresher.completedRuns().makeAsyncIterator()
        let statuses = Locked<[RefreshStatus]>([])
        let updates = await refresher.statusUpdates()
        let watcher = Task {
            for await status in updates {
                statuses.value.append(status)
                if case let .idle(lastCompleted, _, _) = status, lastCompleted != nil { return }
            }
        }
        await refresher.appBecameActive()
        let first = try #require(await runs.next())
        await watcher.value

        let running = statuses.value.filter { if case .running = $0 { true } else { false } }
        #expect(running == [.running(done: 0, total: 150), .running(done: 75, total: 150), .running(done: 150, total: 150)])
        #expect(statuses.value.first == .neverRefreshed)
        #expect(statuses.value.last == .idle(lastCompleted: first.finishedAt, updated: 150, nextDue: Clock.start.addingTimeInterval(Self.day)))
        #expect(await refresher.status == statuses.value.last)

        harness.clock.advance(.seconds(25 * Self.hour))
        await refresher.appBecameActive()
        let second = try #require(await runs.next())
        #expect(second.startedAt == first.finishedAt.addingTimeInterval(25 * Self.hour))
        #expect(second.finishedAt > first.finishedAt)
    }

    // MARK: Transports and network status

    @Test func theOfflinePairNeverStartsARun() async throws {
        let request = URLRequest(url: ScryfallClient.endpoint)
        await #expect(throws: URLError(.notConnectedToInternet)) { _ = try await OfflineScryfallTransport().send(request) }
        let offline: any NetworkStatus = FixedNetworkStatus(available: false)
        #expect(await offline.isAvailable == false)
        #expect(await offline.isConstrained == false)
        let constrained: any NetworkStatus = FixedNetworkStatus(available: true, constrained: true)
        #expect(await constrained.isAvailable)
        #expect(await constrained.isConstrained)
        for await _ in offline.changes() { Issue.record("a fixed network status changed") }

        let harness = try await Harness(copies: 10)
        let refresher = harness.makeRefresher(transport: OfflineScryfallTransport(), network: offline)
        await refresher.appBecameActive()
        #expect(await refresher.refreshNow() == nil)
        await refresher.refresh(printIDs: Set(harness.collection), trigger: .view)
        #expect(try await harness.runRows().isEmpty)
        #expect(await refresher.status == .waitingForNetwork)
    }

    @Test func theURLSessionTransportIsEphemeralWithNoCookiesOrCacheAndA30SecondTimeout() {
        let configuration = URLSessionScryfallTransport().session.configuration
        #expect(configuration.httpCookieStorage == nil)
        #expect(configuration.httpShouldSetCookies == false)
        #expect(configuration.httpCookieAcceptPolicy == .never)
        #expect(configuration.urlCache == nil)
        #expect(configuration.requestCachePolicy == .reloadIgnoringLocalCacheData)
        #expect(configuration.timeoutIntervalForRequest == 30)
        #expect(configuration.urlCredentialStorage == nil)
    }

    @Test func theURLSessionTransportAsksForEnglishOnEveryRequest() {
        let headers = URLSessionScryfallTransport().session.configuration.httpAdditionalHeaders
        #expect(headers?["Accept-Language"] as? String == "en")
        #expect(headers?.count == 1)
    }

    @Test func theURLSessionTransportFollowsRedirectsOnlyToScryfallOverHTTPS() throws {
        let allowed = ["https://api.scryfall.com/cards/collection", "https://cards.scryfall.io/normal/front/a/b/c.jpg"]
        for text in allowed {
            #expect(URLSessionScryfallTransport.followsRedirect(to: URL(string: text)), "\(text)")
        }
        let refused = [
            "http://cards.scryfall.io/normal/front/a/b/c.jpg", "https://example.com/c.jpg",
            "https://cards.scryfall.io.example.com/c.jpg", "https://svgs.scryfall.io/card-symbols/W.svg",
        ]
        for text in refused {
            #expect(!URLSessionScryfallTransport.followsRedirect(to: URL(string: text)), "\(text)")
        }
        #expect(!URLSessionScryfallTransport.followsRedirect(to: nil))
        #expect(URLSessionScryfallTransport().session.delegate is URLSessionScryfallTransport.RedirectGuard)
    }

    @Test func theSystemNetworkStatusAnswersAndItsChangeStreamsEnd() async {
        let status: any NetworkStatus = SystemNetworkStatus()
        _ = await status.isAvailable
        _ = await status.isConstrained
        let listener = Task { for await _ in status.changes() {} }
        listener.cancel()
        await listener.value
    }
}
