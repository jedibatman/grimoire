// Progressive catalog refresh (change add-ios-catalog-and-collection, Decisions 7 to 10):
// asks Scryfall's `/cards/collection` for the prints that are due, 75 at a time through one
// limiter, and writes each batch's answer to catalog_print_overlay as it arrives. It never
// writes a copy. A print is due when the bundled catalog holds it and it has no overlay row,
// or its row is over 24 hours old (7 days for a `missing` row). After a run ends
// `rate_limited` or `failed`, no run of any trigger starts for an hour; the hour is derived
// at launch from the newest finished run row, so it survives a relaunch.
import Foundation
import GRDB

public enum RefreshTrigger: String, Sendable { case schedule, manual, view }

public enum RefreshOutcome: String, Sendable { case completed, offline, rateLimited = "rate_limited", failed, interrupted }

/// One run that ended in this process; the app records it as `refresh_done`.
public struct RefreshRunSummary: Sendable, Equatable {
    public let trigger: RefreshTrigger, outcome: RefreshOutcome
    public let requested: Int, updated: Int, notFound: Int, batches: Int
    public let startedAt: Date, finishedAt: Date
}

public enum RefreshStatus: Sendable, Equatable {
    /// No run has completed and no collection print is known to be due.
    case neverRefreshed
    /// No run in progress. `lastCompleted` and `updated` are the newest completed run's (nil
    /// and 0 when none has completed); `nextDue` is when the earliest collection print falls
    /// due (at or before now when one is due now), nil when the collection holds no print the
    /// catalog has or none has been looked at yet.
    case idle(lastCompleted: Date?, updated: Int, nextDue: Date?)
    case running(done: Int, total: Int)
    /// The network was unavailable at the last look.
    case waitingForNetwork
    /// No run starts until `until`; `rateLimited` when Scryfall asked the app to slow down.
    case backingOff(until: Date, rateLimited: Bool)
}

public protocol NetworkStatus: Sendable {
    var isAvailable: Bool { get async }
    var isConstrained: Bool { get async }      // Low Data Mode
    func changes() -> AsyncStream<Void>
}

public actor CatalogRefresher {
    static let batchSize = ScryfallClient.maxIdentifiers
    static let presentDueAfter: TimeInterval = 86_400
    static let missingDueAfter: TimeInterval = 604_800
    static let backOffFor: TimeInterval = 3_600
    static let serverRetryDelays: [Duration] = [.seconds(2), .seconds(4), .seconds(8)]
    static let chunkSize = 500

    /// The run in progress. `queued` holds every id the run has taken on, `sent` those already
    /// in a request; a view's prints go to the front of `pending`.
    private struct Run {
        let trigger: RefreshTrigger
        let startedAt: Date
        let viewed: Set<UUID>
        var pending: [UUID]
        var queued: Set<UUID>
        var sent: Set<UUID> = []
        var rowID: Int64?
        var done = 0, batches = 0
        var counts = RefreshRuns.Counts()
        var stopReason: RefreshOutcome?
        /// Set when the run starts finishing; a view arriving after that waits for a follow-up run.
        var closing = false
        var task: Task<RefreshRunSummary, Never>?
    }

    private let catalog: EffectiveCatalog
    private let user: UserDatabase
    private let client: ScryfallClient
    private let network: any NetworkStatus
    private let limiter: RateLimiter
    private let now: @Sendable () -> Date
    private let sleep: @Sendable (Duration) async throws -> Void
    /// The bundled catalog's `seed.source_updated_at`; nil when unreadable.
    private let sourceDate: Date?

    private var run: Run?
    /// Counts the runs started, so a trigger whose due prints were read across a run's start reads them again.
    private var runsStarted = 0
    private var backOff: (until: Date, rateLimited: Bool)?
    private var lastCompleted: (finishedAt: Date, updated: Int)?
    private var nextDue: Date?
    private var networkUnavailable = false
    private var isActive = false
    /// Set when the app leaves the foreground and cleared when it becomes active: nothing
    /// starts a run in between. (The app calls `appBecameActive()` at launch, so a refresher
    /// starts out not in the background.)
    private var inBackground = false
    /// Counts the times the app left the foreground, so a trigger that awaited across one starts nothing.
    private var backgroundings = 0
    /// The run the latest `appEnteredBackground()` found in progress; nil when it found none.
    private var stoppedByBackground: Task<RefreshRunSummary, Never>?
    private var networkWatch: Task<Void, Never>?
    /// Publishes the status when the back-off hour ends.
    private var backOffTimer: Task<Void, Never>?
    /// A `schedule` trigger that came while a run was stopping or finishing; it starts a run once that one ends.
    private var resumeSchedule = false
    /// Viewed prints that came while a run was stopping or finishing; a `view` run sends them once it ends.
    private var lateViews: Set<UUID> = []
    private var statusListeners: [UUID: AsyncStream<RefreshStatus>.Continuation] = [:]
    private var runListeners: [UUID: AsyncStream<RefreshRunSummary>.Continuation] = [:]
    private var lastPublished: RefreshStatus?
    /// Tests only: awaited in `finish` just before the run row's write.
    private var beforeFinishWrite: (@Sendable () async -> Void)?

    /// Finishes an unfinished run row as `interrupted` (with no summary: no run ended in this
    /// process) and backs off when the newest finished row is `rate_limited` or `failed`.
    public init(catalog: EffectiveCatalog, user: UserDatabase, transport: any ScryfallTransport,
                network: any NetworkStatus, appVersion: String,
                now: @escaping @Sendable () -> Date = { Date() },
                sleep: @escaping @Sendable (Duration) async throws -> Void = { try await Task.sleep(for: $0) }) {
        self.catalog = catalog
        self.user = user
        self.network = network
        self.now = now
        self.sleep = sleep
        client = ScryfallClient(transport: transport, appVersion: appVersion)
        limiter = RateLimiter(now: now, sleep: sleep)
        sourceDate = catalog.catalog.flatMap { Timestamp.date(from: $0.manifest.seed.sourceUpdatedAt) }
        let launch = try? user.writer.write { db in try RefreshRuns.launch(db, now: now()) }
        if let newest = launch?.newestFinished, newest.outcome == .rateLimited || newest.outcome == .failed {
            backOff = (newest.finishedAt.addingTimeInterval(Self.backOffFor), newest.outcome == .rateLimited)
        }
        lastCompleted = launch?.lastCompleted
    }

    /// Ends every listener's stream, so a loop over `statusUpdates()` or `completedRuns()`
    /// finishes when the refresher goes away.
    deinit {
        networkWatch?.cancel()
        backOffTimer?.cancel()
        statusListeners.values.forEach { $0.finish() }
        runListeners.values.forEach { $0.finish() }
    }

    // MARK: Test seams

    /// Whether the run in progress has been told to stop.
    var isStopping: Bool { run?.stopReason != nil }
    /// Whether a `schedule` run starts when the run in progress ends.
    var resumesScheduleAfterRun: Bool { resumeSchedule }
    func setBeforeFinishWrite(_ hook: @escaping @Sendable () async -> Void) { beforeFinishWrite = hook }

    // MARK: Triggers

    /// May start a `schedule` run: when the network is available and not in Low Data Mode, no
    /// run is in progress, no back-off hour is pending, and a collection print is due.
    public func appBecameActive() async {
        isActive = true
        inBackground = false
        watchNetwork()
        _ = await startCollectionRun(.schedule)
    }

    /// Cancels a run in progress as `interrupted`.
    public func appEnteredBackground() {
        isActive = false
        inBackground = true
        resumeSchedule = false
        backgroundings += 1
        stoppedByBackground = run?.task
        stop(.interrupted)
    }

    /// The summary of the run the latest `appEnteredBackground()` found in progress, once that
    /// run has ended (usually `interrupted`); nil when it found none. The app awaits it to
    /// record the run's `refresh_done` before it writes its usage log in the background.
    public func stoppedRun() async -> RefreshRunSummary? {
        await stoppedByBackground?.value
    }

    /// A `manual` run over the collection's due prints, answered when it ends; nil when no run
    /// starts (nothing due, a run in progress, the back-off hour, no network, or the app in
    /// the background).
    public func refreshNow() async -> RefreshRunSummary? {
        guard !inBackground, let task = await startCollectionRun(.manual) else { return nil }
        return await task.value
    }

    /// Queues the due prints among `printIDs` at the front: they join a run in progress, or
    /// start a run of `trigger` (also in Low Data Mode unless the trigger is `schedule`).
    /// A run that is stopping or finishing keeps them for a `view` run once it ends. Nothing
    /// happens during the back-off hour, in the background, or, when no run is in progress, offline.
    public func refresh(printIDs: Set<UUID>, trigger: RefreshTrigger) async {
        let backgroundings = backgroundings
        guard !printIDs.isEmpty, !inBackground, !isBackingOff else { return }
        guard let due = try? await dueState(among: printIDs).due, !due.isEmpty,
              backgroundings == self.backgroundings
        else { return }
        if run != nil {
            join(due)
            return
        }
        guard await checkNetwork() else { return }
        if trigger == .schedule, await network.isConstrained { return }
        // A run that started and ended during those awaits may have stored some of `due`, so
        // the due prints are read again, until no run has started while they were read.
        var fresh = due
        while true {
            guard backgroundings == self.backgroundings, !isBackingOff else { return }
            if run != nil {
                join(fresh)
                return
            }
            let started = runsStarted
            guard let again = try? await dueState(among: printIDs).due else { return }
            fresh = again
            if started == runsStarted { break }
        }
        guard !fresh.isEmpty, backgroundings == self.backgroundings, !isBackingOff, run == nil else { return }
        start(trigger, pending: fresh, viewed: printIDs)
    }

    /// Looks at the collection again, as a run's start and end do, so the status follows
    /// copies added or deleted since: `nextDue` is set again (a never-refreshed status turns
    /// idle once a collection print is known) and a changed status is published. It sends
    /// nothing, and does nothing while a run is in progress or a back-off hour is under way.
    public func lookAtCollection() async {
        guard run == nil, !isBackingOff else { return }
        guard let state = try? await collectionDueState(), run == nil, !isBackingOff else { return }
        nextDue = state.nextDue
        publishStatus()
    }

    // MARK: Status

    public var status: RefreshStatus {
        if let run { return .running(done: run.done, total: run.queued.count) }
        if let backOff, now() < backOff.until { return .backingOff(until: backOff.until, rateLimited: backOff.rateLimited) }
        if networkUnavailable { return .waitingForNetwork }
        if lastCompleted == nil && nextDue == nil { return .neverRefreshed }
        return .idle(lastCompleted: lastCompleted?.finishedAt, updated: lastCompleted?.updated ?? 0, nextDue: nextDue)
    }

    /// The current status at once, then each change.
    public func statusUpdates() -> AsyncStream<RefreshStatus> {
        let (stream, continuation) = AsyncStream.makeStream(of: RefreshStatus.self)
        let id = UUID()
        continuation.onTermination = { [weak self] _ in Task { await self?.removeStatusListener(id) } }
        statusListeners[id] = continuation
        continuation.yield(status)
        scheduleBackOffEnd()
        return stream
    }

    /// Each run that ends from now on, whatever its outcome.
    public func completedRuns() -> AsyncStream<RefreshRunSummary> {
        let (stream, continuation) = AsyncStream.makeStream(of: RefreshRunSummary.self)
        let id = UUID()
        continuation.onTermination = { [weak self] _ in Task { await self?.removeRunListener(id) } }
        runListeners[id] = continuation
        return stream
    }

    private func removeStatusListener(_ id: UUID) { statusListeners[id] = nil }
    private func removeRunListener(_ id: UUID) { runListeners[id] = nil }

    private func publishStatus() {
        let current = status
        guard current != lastPublished else { return }
        lastPublished = current
        statusListeners.values.forEach { $0.yield(current) }
    }

    private var isBackingOff: Bool { backOff.map { now() < $0.until } ?? false }

    /// Wakes at the end of a pending back-off hour, through the injected `sleep`, to publish the status.
    private func scheduleBackOffEnd() {
        guard backOffTimer == nil, let backOff else { return }
        let wait = backOff.until.timeIntervalSince(now())
        guard wait > 0 else { return }
        let sleep = sleep
        let milliseconds = max(1, Int64((wait * 1_000 - 0.001).rounded(.up)))
        backOffTimer = Task { [weak self] in
            do { try await sleep(.milliseconds(milliseconds)) } catch { return }
            await self?.backOffEnded()
        }
    }

    private func backOffEnded() {
        backOffTimer = nil
        if isBackingOff {
            scheduleBackOffEnd()
        } else {
            publishStatus()
        }
    }

    // MARK: Starting and stopping

    /// Starts a run over the collection's due prints. The collection is looked at before the
    /// network and Low Data Mode, so `nextDue` is known even when no run starts.
    private func startCollectionRun(_ trigger: RefreshTrigger) async -> Task<RefreshRunSummary, Never>? {
        let backgroundings = backgroundings
        guard !inBackground, !runBlocks(trigger), !isBackingOff else {
            publishStatus()
            return nil
        }
        guard var state = try? await collectionDueState() else { return nil }
        nextDue = state.nextDue
        publishStatus()
        guard await checkNetwork() else { return nil }
        if trigger == .schedule, await network.isConstrained { return nil }
        // A run that started and ended during those awaits may have stored some of the due
        // prints, so they are read again, until no run has started while they were read.
        while !state.due.isEmpty {
            guard backgroundings == self.backgroundings, !runBlocks(trigger), !isBackingOff else { return nil }
            let started = runsStarted
            guard let again = try? await collectionDueState() else { return nil }
            state = again
            if started == runsStarted { break }
        }
        guard !state.due.isEmpty, backgroundings == self.backgroundings, !runBlocks(trigger), !isBackingOff else { return nil }
        return start(trigger, pending: state.due, viewed: [])
    }

    /// Whether a run is in progress. A `schedule` trigger meeting a run that is stopping or
    /// finishing is kept, to start once that run ends.
    private func runBlocks(_ trigger: RefreshTrigger) -> Bool {
        guard let run else { return false }
        if trigger == .schedule, run.stopReason != nil || run.closing { resumeSchedule = true }
        return true
    }

    @discardableResult
    private func start(_ trigger: RefreshTrigger, pending: [UUID], viewed: Set<UUID>) -> Task<RefreshRunSummary, Never> {
        runsStarted += 1
        run = Run(trigger: trigger, startedAt: now(), viewed: viewed, pending: pending, queued: Set(pending))
        let task = Task { await self.execute() }
        run?.task = task
        publishStatus()
        return task
    }

    /// Puts `due` at the front of the run in progress, except prints it has already sent; a
    /// run that is stopping or finishing keeps them for a follow-up `view` run.
    private func join(_ due: [UUID]) {
        guard var current = run else { return }
        guard current.stopReason == nil, !current.closing else {
            lateViews.formUnion(due)
            return
        }
        let front = due.filter { !current.sent.contains($0) }
        guard !front.isEmpty else { return }
        let moved = Set(front)
        current.pending = front + current.pending.filter { !moved.contains($0) }
        current.queued.formUnion(front)
        run = current
        publishStatus()
    }

    private func stop(_ reason: RefreshOutcome) {
        guard run != nil, run?.stopReason == nil else { return }
        run?.stopReason = reason
        run?.task?.cancel()
    }

    // MARK: Network

    /// Reads the network, remembering it for the status.
    private func checkNetwork() async -> Bool {
        let available = await network.isAvailable
        if networkUnavailable == available {
            networkUnavailable = !available
            publishStatus()
        }
        return available
    }

    private func watchNetwork() {
        guard networkWatch == nil else { return }
        let changes = network.changes()
        networkWatch = Task { [weak self] in
            for await _ in changes { await self?.networkChanged() }
        }
    }

    /// A lost network stops the run as `offline`; a returned one resumes the schedule while active.
    private func networkChanged() async {
        guard await checkNetwork() else {
            stop(.offline)
            return
        }
        if isActive { _ = await startCollectionRun(.schedule) }
    }

    // MARK: A run

    private func execute() async -> RefreshRunSummary {
        await finish(perform())
    }

    private func perform() async -> RefreshOutcome {
        guard let started = run else { return .interrupted }
        do {
            run?.rowID = try await write { db in try RefreshRuns.start(db, trigger: started.trigger, at: started.startedAt) }
            try await purgeOverlay()
            // The purge can make more prints due; they never were fetched, so they go first.
            var more = try await dueState(among: started.viewed).due
            if started.trigger != .view { more += try await collectionDueState().due }
            if var current = run {
                var seen = current.queued
                let added = more.filter { seen.insert($0).inserted }
                current.pending = added + current.pending
                current.queued = seen
                run = current
                if !added.isEmpty { publishStatus() }
            }
        } catch {
            return run?.stopReason ?? .failed
        }
        // A view can join while the loop awaits, so the batch is taken from the run as it is
        // after the last await, never from a copy made before it.
        while true {
            if let reason = run?.stopReason { return reason }
            guard run?.pending.isEmpty == false else { return .completed }
            guard await checkNetwork() else { return .offline }
            if let reason = run?.stopReason { return reason }
            guard let current = run, !current.pending.isEmpty else { return .completed }
            let batch = Array(current.pending.prefix(Self.batchSize))
            run?.pending.removeFirst(batch.count)
            run?.sent.formUnion(batch)
            run?.batches += 1
            run?.counts.requested += batch.count
            if let outcome = await send(batch) { return outcome }
        }
    }

    /// Sends one batch until it is answered and stored (nil), or the run must end (its outcome).
    private func send(_ batch: [UUID]) async -> RefreshOutcome? {
        var rateLimitRetried = false
        var serverRetries = 0
        while true {
            let result: ScryfallResult
            do {
                result = try await limiter.run { [client] in try await client.fetch(batch) }
            } catch {
                return run?.stopReason ?? .interrupted
            }
            // A batch answered after the run was stopped is not stored.
            if let reason = run?.stopReason { return reason }
            let wait: Duration
            switch result {
            case let .collection(cards, notFound):
                do {
                    try await store(cards: cards, notFound: notFound)
                } catch {
                    return run?.stopReason ?? .failed
                }
                run?.done += batch.count
                publishStatus()
                return nil
            case let .rateLimited(retryAfter):
                guard !rateLimitRetried else { return .rateLimited }
                rateLimitRetried = true
                wait = retryAfter
            case .retryable:
                guard serverRetries < Self.serverRetryDelays.count else { return .failed }
                wait = Self.serverRetryDelays[serverRetries]
                serverRetries += 1
            case .failed:
                return .failed
            }
            do {
                try await sleep(wait)
            } catch {
                return run?.stopReason ?? .interrupted
            }
            if let reason = run?.stopReason { return reason }
            guard await checkNetwork() else { return .offline }
        }
    }

    /// Writes a batch's answer and the run's counts in one transaction: a `present` row per
    /// card and a `missing` row, with no values, per id Scryfall did not find.
    private func store(cards: [ScryfallCard], notFound: [UUID]) async throws {
        guard let current = run else { return }
        let found = Set(cards.map(\.id))
        let missing = Set(notFound).subtracting(found)
        var counts = current.counts
        counts.updated += found.count
        counts.notFound += missing.count
        let fetchedAt = Timestamp.string(from: now())
        let rowID = current.rowID
        try await write { [counts] db in
            for id in missing {
                try db.execute(
                    sql: "INSERT OR REPLACE INTO catalog_print_overlay (print_id, status, fetched_at) VALUES (?, 'missing', ?)",
                    arguments: [id.uuidString.lowercased(), fetchedAt])
            }
            for card in cards {
                try db.execute(
                    sql: """
                        INSERT OR REPLACE INTO catalog_print_overlay (print_id, status, fetched_at, has_nonfoil, has_foil,
                          has_etched, price_usd, price_usd_foil, price_usd_etched, price_eur, price_eur_foil, price_tix,
                          image_status, image_front, image_back)
                        VALUES (?, 'present', ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
                        """,
                    arguments: [card.id.uuidString.lowercased(), fetchedAt, card.hasNonfoil, card.hasFoil, card.hasEtched]
                        + StatementArguments(card.priceTexts) + [card.imageStatus, card.imageFront, card.imageBack])
            }
            if let rowID { try RefreshRuns.record(db, id: rowID, counts: counts) }
            try Self.notifyOverlayChanged(db)
        }
        run?.counts = counts
    }

    /// Finishes the run row, sets the back-off hour after `rate_limited` or `failed`, tells
    /// the listeners, then starts what arrived while the run was stopping or finishing.
    private func finish(_ outcome: RefreshOutcome) async -> RefreshRunSummary {
        run?.closing = true
        let finishedAt = now()
        let current = run!
        let counts = current.counts
        await beforeFinishWrite?()
        if let rowID = current.rowID {
            try? await write { db in try RefreshRuns.finish(db, id: rowID, outcome: outcome, at: finishedAt, counts: counts) }
        }
        switch outcome {
        case .rateLimited, .failed:
            backOff = (finishedAt.addingTimeInterval(Self.backOffFor), outcome == .rateLimited)
            backOffTimer?.cancel()
            backOffTimer = nil
            scheduleBackOffEnd()
        case .completed: lastCompleted = (finishedAt, counts.updated)
        case .offline, .interrupted: break
        }
        if let state = try? await collectionDueState() { nextDue = state.nextDue }
        run = nil
        let summary = RefreshRunSummary(
            trigger: current.trigger, outcome: outcome, requested: counts.requested, updated: counts.updated,
            notFound: counts.notFound, batches: current.batches, startedAt: current.startedAt, finishedAt: finishedAt)
        publishStatus()
        runListeners.values.forEach { $0.yield(summary) }
        if resumeSchedule || !lateViews.isEmpty { Task { await self.resumeAfterRun() } }
        return summary
    }

    /// Starts the `schedule` run and sends the viewed prints that waited for the last run to
    /// end, under the usual rules (activity, back-off, network).
    private func resumeAfterRun() async {
        let late = lateViews
        lateViews = []
        let resume = resumeSchedule
        resumeSchedule = false
        if resume, isActive { _ = await startCollectionRun(.schedule) }
        if !late.isEmpty { await refresh(printIDs: late, trigger: .view) }
    }

    // MARK: Due prints and the overlay

    /// The collection's due prints and when the earliest of its prints falls due.
    private func collectionDueState() async throws -> (due: [UUID], nextDue: Date?) {
        let ids = try await read { db in
            Set(try String.fetchAll(
                db, sql: "SELECT DISTINCT catalog_print_id FROM copies WHERE catalog_print_id IS NOT NULL"
            ).compactMap(UUID.init(uuidString:)))
        }
        return try await dueState(among: ids)
    }

    /// The due prints among `ids` that the catalog holds, never-fetched first (by id), then
    /// the oldest fetched; and when the earliest of the held prints falls due.
    private func dueState(among ids: Set<UUID>) async throws -> (due: [UUID], nextDue: Date?) {
        guard !ids.isEmpty else { return ([], nil) }
        let held = try await heldPrintIDs(among: ids)
        guard !held.isEmpty else { return ([], nil) }
        let texts = held.map { $0.uuidString.lowercased() }
        let overlays = try await read { db in try PrintOverlay.fetch(db, ids: texts, chunkSize: Self.chunkSize) }
        let current = now()
        var neverFetched: [UUID] = []
        var stale: [(id: UUID, fetchedAt: Date)] = []
        var earliest: Date?
        for id in held {
            guard let overlay = overlays[id] else {
                neverFetched.append(id)
                earliest = min(earliest ?? current, current)
                continue
            }
            let dueAt = overlay.fetchedAt.addingTimeInterval(overlay.status == .missing ? Self.missingDueAfter : Self.presentDueAfter)
            earliest = min(earliest ?? dueAt, dueAt)
            if current > dueAt { stale.append((id, overlay.fetchedAt)) }
        }
        func text(_ id: UUID) -> String { id.uuidString.lowercased() }
        let due = neverFetched.sorted { text($0) < text($1) }
            + stale.sorted { ($0.fetchedAt, text($0.id)) < ($1.fetchedAt, text($1.id)) }.map(\.id)
        return (due, earliest)
    }

    /// At a run's start: deletes overlay rows older than the catalog's source date, and rows
    /// for prints the catalog lacks. A row fetched exactly at the source date is kept (and,
    /// not being later, never applied).
    private func purgeOverlay() async throws {
        guard catalog.isCatalogAvailable else { return }
        let texts = try await read { db in try String.fetchAll(db, sql: "SELECT print_id FROM catalog_print_overlay") }
        let held = try await heldPrintIDs(among: Set(texts.compactMap(UUID.init(uuidString:))))
        let lacking = texts.filter { UUID(uuidString: $0).map { !held.contains($0) } ?? true }
        let source = sourceDate.map(Timestamp.string(from:))
        try await write { db in
            if let source {
                try db.execute(sql: "DELETE FROM catalog_print_overlay WHERE fetched_at < ?", arguments: [source])
            }
            for start in stride(from: 0, to: lacking.count, by: Self.chunkSize) {
                let chunk = Array(lacking[start..<min(start + Self.chunkSize, lacking.count)])
                let placeholders = Array(repeating: "?", count: chunk.count).joined(separator: ", ")
                try db.execute(
                    sql: "DELETE FROM catalog_print_overlay WHERE print_id IN (\(placeholders))",
                    arguments: StatementArguments(chunk))
            }
            try Self.notifyOverlayChanged(db)
        }
    }

    /// catalog_print_overlay is a WITHOUT ROWID table, whose changes SQLite's update hook does not
    /// report, so GRDB's observers (CollectionService.changes()) see them only through this call.
    private static func notifyOverlayChanged(_ db: Database) throws {
        try db.notifyChanges(in: Table("catalog_print_overlay"))
    }

    // MARK: Database access

    // Each access runs in a task of its own, which a cancelled run does not cancel, so a write
    // already under way when a run is stopped completes, and the run's row is still finished.
    // (A batch answered after the stop is not written at all.)

    private func read<T: Sendable>(_ value: @escaping @Sendable (Database) throws -> T) async throws -> T {
        let writer = user.writer
        return try await Task { try await writer.read(value) }.value
    }

    private func write<T: Sendable>(_ updates: @escaping @Sendable (Database) throws -> T) async throws -> T {
        let writer = user.writer
        return try await Task { try await writer.write(updates) }.value
    }

    private func heldPrintIDs(among ids: Set<UUID>) async throws -> Set<UUID> {
        let catalog = catalog
        return try await Task { try await catalog.existingPrintIDs(among: ids) }.value
    }
}
