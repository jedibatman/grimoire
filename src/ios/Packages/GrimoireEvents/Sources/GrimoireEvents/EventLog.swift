// The Usage Log's store, events.sqlite (design, Decisions 4 and 9): a WAL-mode DatabaseQueue
// created and changed only by the migrations in EventLogMigrations.all. `record(_:)` stamps an
// event with its time and session and yields it into one AsyncStream that a single task
// drains, so events are written in call order. Recording never throws and never blocks the
// caller; a failed write is counted and dropped. Nothing here sends anything off the device.
import Foundation
import GRDB
import Synchronization

public struct EventLogCap: Sendable, Equatable {
    public let maxEvents: Int, keepAfterTrim: Int

    /// 50,000 events stored before trimming, 45,000 kept after (design, Usage Log Limits).
    public static let standard = EventLogCap(maxEvents: 50_000, keepAfterTrim: 45_000)
}

/// One stored event, as read back from the log.
public struct StoredEvent: Codable, Sendable, Equatable {
    public let seq: Int64, id: UUID, name: String, occurredAt: String, appVersion: String
    public let sessionID: UUID, schemaVersion: Int, payload: String  // payload: the JSON object text
}

/// An export file written by `EventLog.export(to:)`.
public struct EventExport: Sendable, Equatable {
    public let fileURL: URL, eventCount: Int
}

/// Why the log could not be opened. The app then runs without a log.
enum EventLogError: Error, Equatable {
    case newerSchema                          // DatabaseMigrator.hasBeenSuperseded: a migration this build does not know
    case unreadable                           // open or migration threw; the file is left as found
}

/// An event on its way to the store, stamped when it was recorded.
struct PendingEvent: Sendable {
    let id: UUID, name: String, occurredAt: Date, sessionID: UUID, schemaVersion: Int, payload: String
}

public actor EventLog {
    nonisolated let store: EventStore
    private let continuation: AsyncStream<Queued>.Continuation
    private let now: @Sendable () -> Date
    private let session: Mutex<Session>

    private enum Queued: Sendable {
        case event(PendingEvent)
        case flush(CheckedContinuation<Void, Never>)
    }

    private struct Session {
        var id = UUID()
        var backgroundedAt: Date?
    }

    /// The new-session threshold (design, Usage Log Limits).
    static let newSessionAfter: TimeInterval = 30 * 60

    /// `Application Support/Grimoire/events.sqlite`.
    public static func openDefault(appVersion: String) throws -> EventLog {
        let folder: URL
        do {
            folder = try FileManager.default
                .url(for: .applicationSupportDirectory, in: .userDomainMask, appropriateFor: nil, create: true)
                .appending(path: "Grimoire", directoryHint: .isDirectory)
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        } catch {
            throw EventLogError.unreadable
        }
        return try EventLog(url: folder.appending(path: "events.sqlite"), appVersion: appVersion)
    }

    /// Opens or creates the file at `url` and applies the migrations it lacks. A store this
    /// build cannot read is refused and left as found.
    public init(url: URL, appVersion: String, cap: EventLogCap = .standard,
                now: @escaping @Sendable () -> Date = { Date() }) throws {
        let queue = try Self.openQueue(url: url, migrations: EventLogMigrations.all)
        self.init(queue: queue, appVersion: appVersion, cap: cap, now: now)
    }

    /// A log in memory, for tests and UI tests.
    public static func inMemory(appVersion: String, cap: EventLogCap = .standard,
                                now: @escaping @Sendable () -> Date = { Date() }) throws -> EventLog {
        do {
            let queue = try DatabaseQueue()
            try migrator(for: EventLogMigrations.all).migrate(queue)
            return EventLog(queue: queue, appVersion: appVersion, cap: cap, now: now)
        } catch {
            throw EventLogError.unreadable
        }
    }

    init(queue: DatabaseQueue, appVersion: String, cap: EventLogCap, now: @escaping @Sendable () -> Date) {
        let store = EventStore(queue: queue, appVersion: appVersion, cap: cap)
        let (stream, continuation) = AsyncStream.makeStream(of: Queued.self)
        self.store = store
        self.continuation = continuation
        self.now = now
        session = Mutex(Session())
        // The one drain task holds the store, not the log, and ends when the log is released.
        Task {
            for await queued in stream {
                switch queued {
                case .event(let event): store.write(event)
                case .flush(let waiter): waiter.resume()
                }
            }
        }
    }

    deinit {
        continuation.finish()
    }

    // MARK: Recording

    /// Stamps `event` with the time and session and queues it for the drain task. An invalid
    /// event is counted in `writeFailures` and dropped. Never throws or waits.
    public nonisolated func record(_ event: some UsageEvent) {
        guard event.isValid, let payload = try? event.payload.jsonText() else {
            store.countFailure()
            return
        }
        let name = type(of: event).name.rawValue, schemaVersion = type(of: event).schemaVersion
        // The time, the session, and the place in the queue are taken under one lock, so the
        // stored order is the timestamp order across callers.
        let queued = session.withLock { state in
            let pending = PendingEvent(
                id: UUID(), name: name, occurredAt: now(), sessionID: state.id, schemaVersion: schemaVersion,
                payload: payload)
            return continuation.yield(.event(pending))
        }
        if case .terminated = queued { store.countFailure() }
    }

    /// Waits until every event recorded before the call has been written or dropped. The app
    /// calls it when it enters the background, so a process the system ends there is very
    /// unlikely to lose a recorded event (no background-task assertion holds it open yet);
    /// `clear()` and `export(to:)` call it first themselves.
    public func flush() async {
        await withCheckedContinuation { (waiter: CheckedContinuation<Void, Never>) in
            if case .terminated = continuation.yield(.flush(waiter)) { waiter.resume() }
        }
    }

    // MARK: Sessions

    /// Returns whether a new session started: always on a cold start (the session that began
    /// when the log opened at launch), and otherwise after at least 30 minutes in the background.
    public func appBecameActive(coldStart: Bool) -> Bool {
        let date = now()
        return session.withLock { state in
            defer { state.backgroundedAt = nil }
            if coldStart { return true }
            guard let since = state.backgroundedAt, date.timeIntervalSince(since) >= Self.newSessionAfter else { return false }
            state.id = UUID()
            return true
        }
    }

    /// Notes when the app entered the background; a second call before the app becomes
    /// active keeps the first time.
    public func appEnteredBackground() {
        let date = now()
        session.withLock { state in
            if state.backgroundedAt == nil { state.backgroundedAt = date }
        }
    }

    public var sessionID: UUID { session.withLock { $0.id } }

    public var writeFailures: Int { store.failures }

    // MARK: Reading, export, and Clear

    public func count() throws -> Int {
        try store.queue.read { db in try Int.fetchOne(db, sql: "SELECT count(*) FROM events") ?? 0 }
    }

    /// The newest `limit` events, newest first.
    public func events(limit: Int) throws -> [StoredEvent] {
        try store.queue.read { db in
            try Row.fetchAll(db, sql: "SELECT * FROM events ORDER BY seq DESC LIMIT ?", arguments: [limit])
                .map(EventStore.storedEvent)
        }
    }

    /// Writes every stored event, in `seq` order, to a JSON Lines file in `directory` named
    /// `grimoire-usage-events-<UTC yyyyMMddTHHmmssZ>.jsonl` (design, Usage Log Export).
    /// Events recorded before the call are written first. A second export in the same second
    /// replaces the first file.
    public func export(to directory: URL) async throws -> EventExport {
        await flush()
        let date = now()
        let events = try await store.queue.read { db in
            try Row.fetchAll(db, sql: "SELECT * FROM events ORDER BY seq").map(EventStore.storedEvent)
        }
        let header = ExportHeader(
            appVersion: store.appVersion, eventCount: events.count, exportedAt: EventTime.seconds(date),
            format: "grimoire-usage-events", version: 1)
        var text = String(decoding: try EventJSON.encoder.encode(header), as: UTF8.self) + "\n"
        for event in events {
            text += try Self.exportLine(event) + "\n"
        }
        let url = directory.appending(path: "grimoire-usage-events-\(EventTime.fileStamp(date)).jsonl")
        try Data(text.utf8).write(to: url, options: .atomic)
        return EventExport(fileURL: url, eventCount: events.count)
    }

    /// Deletes every event, those recorded before the call included, and returns how many were
    /// removed. It touches only events.sqlite.
    public func clear() async throws -> Int {
        await flush()
        return try await store.queue.write { db in
            try db.execute(sql: "DELETE FROM events")
            return db.changesCount
        }
    }

    private struct ExportHeader: Encodable {
        let appVersion: String, eventCount: Int, exportedAt: String, format: String, version: Int

        enum CodingKeys: String, CodingKey {
            case appVersion = "app_version", eventCount = "event_count", exportedAt = "exported_at", format, version
        }
    }

    /// One event line with sorted keys; the stored payload text is the `payload` object.
    private static func exportLine(_ event: StoredEvent) throws -> String {
        func string(_ value: String) throws -> String {
            String(decoding: try EventJSON.encoder.encode(value), as: UTF8.self)
        }
        return "{\"app_version\":\(try string(event.appVersion))"
            + ",\"id\":\(try string(event.id.uuidString.lowercased()))"
            + ",\"name\":\(try string(event.name))"
            + ",\"occurred_at\":\(try string(event.occurredAt))"
            + ",\"payload\":\(event.payload)"
            + ",\"schema_version\":\(event.schemaVersion)"
            + ",\"session_id\":\(try string(event.sessionID.uuidString.lowercased()))}"
    }

    // MARK: Opening

    /// Opens or creates the file at `url` with `migrations` applied. An existing file is
    /// checked read-only and its pending migrations rehearsed on a copy in memory first, so
    /// a file this build refuses is never written. Throws `EventLogError`.
    static func openQueue(url: URL, migrations: [EventMigration]) throws -> DatabaseQueue {
        let migrator = migrator(for: migrations)
        if FileManager.default.fileExists(atPath: url.path) {
            try checkAndRehearse(url: url, migrator: migrator)
        }
        do {
            // WAL from the first statement, so a crash partway through a migration leaves an
            // unfinished WAL transaction SQLite ignores, never a hot rollback journal.
            var configuration = Configuration()
            configuration.journalMode = .wal
            let queue = try DatabaseQueue(path: url.path, configuration: configuration)
            do {
                try migrator.migrate(queue)
            } catch {
                try? queue.close()
                throw error
            }
            return queue
        } catch {
            // A new file whose migration failed is kept, not deleted: a second open at the same
            // moment could be using it. It holds no event, and the next open rehearses what is
            // still pending.
            throw EventLogError.unreadable
        }
    }

    /// The migrator for `migrations`, in list order. `eraseDatabaseOnSchemaChange` is never set.
    static func migrator(for migrations: [EventMigration]) -> DatabaseMigrator {
        var migrator = DatabaseMigrator()
        for migration in migrations {
            let migrate = migration.migrate
            migrator.registerMigration(migration.identifier) { db in try migrate(db) }
        }
        return migrator
    }

    /// Throws `.newerSchema` when the file holds a migration `migrator` does not know, and
    /// `.unreadable` when it cannot be read or its pending migrations fail on a copy in memory.
    private static func checkAndRehearse(url: URL, migrator: DatabaseMigrator) throws {
        let opened: (queue: DatabaseQueue, superseded: Bool, complete: Bool)
        do {
            opened = try inspect(path: url.path, migrator: migrator)
        } catch {
            // A read-only connection cannot open a WAL store whose -wal and -shm files are gone.
            // With no -wal file there is no WAL content to miss, so read the file as immutable.
            guard !FileManager.default.fileExists(atPath: url.path + "-wal") else { throw EventLogError.unreadable }
            do {
                opened = try inspect(path: immutableURI(url), migrator: migrator)
            } catch {
                throw EventLogError.unreadable
            }
        }
        defer { try? opened.queue.close() }
        if opened.superseded { throw EventLogError.newerSchema }
        guard !opened.complete else { return }
        do {
            let rehearsal = try DatabaseQueue()
            try opened.queue.backup(to: rehearsal)
            try migrator.migrate(rehearsal)
        } catch {
            throw EventLogError.unreadable
        }
    }

    /// Opens `path` read-only and reads the migration state; closes the connection on failure.
    private static func inspect(
        path: String, migrator: DatabaseMigrator
    ) throws -> (queue: DatabaseQueue, superseded: Bool, complete: Bool) {
        var configuration = Configuration()
        configuration.readonly = true
        let queue = try DatabaseQueue(path: path, configuration: configuration)
        do {
            let (superseded, complete) = try queue.read { db in
                (try migrator.hasBeenSuperseded(db), try migrator.hasCompletedMigrations(db))
            }
            return (queue, superseded, complete)
        } catch {
            try? queue.close()
            throw error
        }
    }

    /// `file:<path>?immutable=1`, for reading a file that must not be written.
    private static func immutableURI(_ url: URL) -> String {
        var components = URLComponents()
        components.scheme = "file"
        components.path = url.standardizedFileURL.path
        components.percentEncodedQuery = "immutable=1"
        return components.string ?? "file:\(url.path)?immutable=1"
    }
}

/// The database the drain task writes and the log reads, with the failure count.
final class EventStore: Sendable {
    let queue: DatabaseQueue
    let appVersion: String
    let cap: EventLogCap
    private let failureCount = Mutex(0)

    init(queue: DatabaseQueue, appVersion: String, cap: EventLogCap) {
        self.queue = queue
        self.appVersion = appVersion
        self.cap = cap
    }

    var failures: Int { failureCount.withLock { $0 } }

    func countFailure() {
        failureCount.withLock { $0 += 1 }
    }

    /// Inserts `event` and, when more than `cap.maxEvents` are stored, deletes the oldest
    /// until `cap.keepAfterTrim` remain, in one transaction. A failure is counted, not thrown.
    func write(_ event: PendingEvent) {
        do {
            try queue.write { db in
                try db.execute(
                    sql: """
                        INSERT INTO events (id, name, occurred_at, app_version, session_id, schema_version, payload)
                        VALUES (?, ?, ?, ?, ?, ?, ?)
                        """,
                    arguments: [
                        event.id.uuidString.lowercased(), event.name, EventTime.milliseconds(event.occurredAt), appVersion,
                        event.sessionID.uuidString.lowercased(), event.schemaVersion, event.payload,
                    ])
                let stored = try Int.fetchOne(db, sql: "SELECT count(*) FROM events") ?? 0
                if stored > cap.maxEvents {
                    try db.execute(
                        sql: "DELETE FROM events WHERE seq <= (SELECT seq FROM events ORDER BY seq DESC LIMIT 1 OFFSET ?)",
                        arguments: [cap.keepAfterTrim])
                }
            }
        } catch {
            countFailure()
        }
    }

    static func storedEvent(_ row: Row) throws -> StoredEvent {
        guard let id = UUID(uuidString: row["id"]), let sessionID = UUID(uuidString: row["session_id"]) else {
            throw DatabaseError(resultCode: .SQLITE_MISMATCH, message: "An event's id or session_id is not a UUID.")
        }
        return StoredEvent(
            seq: row["seq"], id: id, name: row["name"], occurredAt: row["occurred_at"], appVersion: row["app_version"],
            sessionID: sessionID, schemaVersion: row["schema_version"], payload: row["payload"])
    }
}

/// UTC time texts: `occurred_at` (milliseconds), `exported_at` (seconds), and the export
/// file name's stamp.
enum EventTime {
    private static let calendar: Calendar = {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = .gmt
        return calendar
    }()

    /// `YYYY-MM-DDTHH:MM:SS.sssZ`, rounded to the nearest millisecond.
    static func milliseconds(_ date: Date) -> String {
        let total = Int64((date.timeIntervalSince1970 * 1000).rounded())
        let (seconds, millis) = total.quotientAndRemainder(dividingBy: 1000)
        let whole = millis < 0 ? seconds - 1 : seconds
        let fraction = millis < 0 ? millis + 1000 : millis
        let parts = components(Date(timeIntervalSince1970: TimeInterval(whole)))
        return String(
            format: "%04d-%02d-%02dT%02d:%02d:%02d.%03dZ", parts.year, parts.month, parts.day, parts.hour, parts.minute,
            parts.second, Int(fraction))
    }

    /// `YYYY-MM-DDTHH:MM:SSZ`.
    static func seconds(_ date: Date) -> String {
        let parts = components(date)
        return String(
            format: "%04d-%02d-%02dT%02d:%02d:%02dZ", parts.year, parts.month, parts.day, parts.hour, parts.minute,
            parts.second)
    }

    /// `yyyyMMddTHHmmssZ`.
    static func fileStamp(_ date: Date) -> String {
        let parts = components(date)
        return String(
            format: "%04d%02d%02dT%02d%02d%02dZ", parts.year, parts.month, parts.day, parts.hour, parts.minute, parts.second)
    }

    private static func components(_ date: Date) -> (year: Int, month: Int, day: Int, hour: Int, minute: Int, second: Int) {
        let floored = Date(timeIntervalSince1970: date.timeIntervalSince1970.rounded(.down))
        let parts = calendar.dateComponents([.year, .month, .day, .hour, .minute, .second], from: floored)
        return (parts.year ?? 0, parts.month ?? 0, parts.day ?? 0, parts.hour ?? 0, parts.minute ?? 0, parts.second ?? 0)
    }
}
