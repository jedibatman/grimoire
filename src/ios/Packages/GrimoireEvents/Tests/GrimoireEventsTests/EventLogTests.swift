// The usage log store (design, Decision 9, and Interfaces, `events.sqlite`): events written in
// call order by one drain task, sessions, the cap, Clear, the export file, a write failure
// that is counted and never thrown, and an open that refuses a store this build cannot read
// without writing to it.
import Foundation
import GRDB
import Synchronization
import Testing
@testable import GrimoireEvents

private struct Numbered: UsageEvent {
    static let name: EventName = "numbered"
    let caller: Int, index: Int
    var payload: EventPayload {
        var payload = EventPayload()
        payload.set("caller", caller)
        payload.set("index", index)
        return payload
    }
}

private struct Versioned: UsageEvent {
    static let name: EventName = "versioned"
    static let schemaVersion = 3
    var payload: EventPayload { EventPayload() }
}

private struct Unnamed: UsageEvent {
    static let name: EventName = "Not A Name"
    var payload: EventPayload { EventPayload() }
}

private struct NotANumber: UsageEvent {
    static let name: EventName = "not_a_number"
    var payload: EventPayload {
        var payload = EventPayload()
        payload.set("ratio", Double.nan)
        return payload
    }
}

/// A clock the test moves by hand.
final class TestClock: Sendable {
    private let date: Mutex<Date>

    init(_ date: Date = Date(timeIntervalSince1970: 1_796_724_900)) {   // 2026-12-08T10:15:00Z
        self.date = Mutex(date)
    }

    var now: @Sendable () -> Date { { [self] in date.withLock { $0 } } }

    func advance(minutes: Double) {
        date.withLock { $0 = $0.addingTimeInterval(minutes * 60) }
    }

    func set(_ value: Date) {
        date.withLock { $0 = value }
    }
}

struct EventLogTests {
    static let appVersion = "0.1.0 (1)"

    @Test func recordsFromSeveralTasksAreStoredInCallOrderPerCallerWithEveryField() async throws {
        let clock = TestClock()
        let log = try EventLog.inMemory(appVersion: Self.appVersion, now: clock.now)
        await withTaskGroup(of: Void.self) { group in
            for caller in 0..<4 {
                group.addTask {
                    for index in 0..<25 { log.record(Numbered(caller: caller, index: index)) }
                }
            }
        }
        await log.flush()

        let stored = try await log.events(limit: 1_000)
        #expect(stored.count == 100)
        #expect(stored.map(\.seq) == stored.map(\.seq).sorted(by: >))   // newest first
        let inOrder = stored.reversed()
        let session = await log.sessionID
        for caller in 0..<4 {
            let indices = try inOrder.compactMap { event -> Int? in
                let payload = try JSONSerialization.jsonObject(with: Data(event.payload.utf8)) as? [String: Int]
                return payload?["caller"] == caller ? payload?["index"] : nil
            }
            #expect(indices == Array(0..<25))
        }
        #expect(Set(stored.map(\.id)).count == 100)
        for event in stored {
            #expect(event.name == "numbered")
            #expect(event.occurredAt == "2026-12-08T10:15:00.000Z")
            #expect(event.appVersion == Self.appVersion)
            #expect(event.sessionID == session)
            #expect(event.schemaVersion == 1)
            #expect(event.payload.hasPrefix(#"{"caller":"#))
        }
    }

    @Test func storedOrderMatchesTimestampOrderAcrossConcurrentCallers() async throws {
        // Each reading of the clock is one millisecond later, and the clock pauses a little
        // after it is read, so a caller stamped first could otherwise be queued second.
        let ticks = Mutex(0)
        let clock: @Sendable () -> Date = {
            let tick = ticks.withLock { tick in
                tick += 1
                return tick
            }
            usleep(UInt32.random(in: 0...200))
            return Date(timeIntervalSince1970: 1_796_724_900 + Double(tick) / 1000)
        }
        let log = try EventLog.inMemory(appVersion: Self.appVersion, now: clock)
        await withTaskGroup(of: Void.self) { group in
            for caller in 0..<6 {
                group.addTask {
                    for index in 0..<30 { log.record(Numbered(caller: caller, index: index)) }
                }
            }
        }
        await log.flush()
        let times = try await log.events(limit: 1_000).reversed().map(\.occurredAt)
        #expect(times.count == 180)
        #expect(times == times.sorted())
        #expect(Set(times).count == 180)
    }

    @Test func eachEventIsStampedWithTheTimeItWasRecordedInMilliseconds() async throws {
        let clock = TestClock(Date(timeIntervalSince1970: 1_796_724_900.120))
        let log = try EventLog.inMemory(appVersion: Self.appVersion, now: clock.now)
        log.record(Versioned())
        clock.advance(minutes: 1)
        log.record(Numbered(caller: 0, index: 0))
        await log.flush()
        let stored = try await log.events(limit: 10)
        #expect(stored.map(\.occurredAt) == ["2026-12-08T10:16:00.120Z", "2026-12-08T10:15:00.120Z"])
        #expect(stored.map(\.schemaVersion) == [1, 3])
        #expect(stored[1].payload == "{}")
    }

    @Test func anInvalidEventIsDroppedAndCounted() async throws {
        let log = try EventLog.inMemory(appVersion: Self.appVersion)
        log.record(Unnamed())
        log.record(NotANumber())
        log.record(Versioned())
        await log.flush()
        #expect(try await log.count() == 1)
        #expect(await log.writeFailures == 2)
    }

    @Test func aColdStartBeginsASessionAndOnlyThirtyMinutesInTheBackgroundStartsANewOne() async throws {
        let clock = TestClock()
        let log = try EventLog.inMemory(appVersion: Self.appVersion, now: clock.now)
        let launched = await log.sessionID
        log.record(Versioned())                               // recorded during launch, before activation
        #expect(await log.appBecameActive(coldStart: true))
        #expect(await log.sessionID == launched)
        log.record(Versioned())

        await log.appEnteredBackground()
        clock.advance(minutes: 29)
        #expect(await !log.appBecameActive(coldStart: false))
        #expect(await log.sessionID == launched)

        await log.appEnteredBackground()
        clock.advance(minutes: 30)
        #expect(await log.appBecameActive(coldStart: false))
        let next = await log.sessionID
        #expect(next != launched)
        log.record(Versioned())

        await log.flush()
        let sessions = try await log.events(limit: 10).reversed().map(\.sessionID)
        #expect(sessions == [launched, launched, next])
    }

    @Test func becomingActiveWithoutABackgroundKeepsTheSession() async throws {
        let clock = TestClock()
        let log = try EventLog.inMemory(appVersion: Self.appVersion, now: clock.now)
        let session = await log.sessionID
        clock.advance(minutes: 120)
        #expect(await !log.appBecameActive(coldStart: false))
        #expect(await log.sessionID == session)
    }

    @Test func theBackgroundTimeCountsFromTheFirstBackgroundEntry() async throws {
        let clock = TestClock()
        let log = try EventLog.inMemory(appVersion: Self.appVersion, now: clock.now)
        await log.appEnteredBackground()
        clock.advance(minutes: 20)
        await log.appEnteredBackground()
        clock.advance(minutes: 10)
        #expect(await log.appBecameActive(coldStart: false))
    }

    @Test func theStandardCapIsFiftyThousandTrimmedToFortyFiveThousand() {
        #expect(EventLogCap.standard == EventLogCap(maxEvents: 50_000, keepAfterTrim: 45_000))
    }

    @Test func theEleventhEventWithACapOfTenLeavesTheNewestSeven() async throws {
        let log = try EventLog.inMemory(appVersion: Self.appVersion, cap: EventLogCap(maxEvents: 10, keepAfterTrim: 7))
        for index in 0..<10 { log.record(Numbered(caller: 0, index: index)) }
        await log.flush()
        #expect(try await log.count() == 10)

        log.record(Numbered(caller: 0, index: 10))
        await log.flush()
        #expect(try await log.count() == 7)
        let kept = try await log.events(limit: 100).map(\.payload)
        #expect(kept == (4...10).reversed().map { #"{"caller":0,"index":\#($0)}"# })
        #expect(await log.writeFailures == 0)
    }

    @Test func clearReturnsTheCountAndLeavesNone() async throws {
        let log = try EventLog.inMemory(appVersion: Self.appVersion)
        for index in 0..<5 { log.record(Numbered(caller: 0, index: index)) }
        await log.flush()
        #expect(try await log.clear() == 5)
        #expect(try await log.count() == 0)
        #expect(try await log.clear() == 0)
    }

    @Test func clearWaitsForEventsRecordedBeforeIt() async throws {
        let log = try EventLog.inMemory(appVersion: Self.appVersion)
        for index in 0..<200 { log.record(Numbered(caller: 0, index: index)) }
        #expect(try await log.clear() == 200)
        #expect(try await log.count() == 0)
    }

    @Test func exportIncludesEventsRecordedBeforeIt() async throws {
        let folder = try TemporaryFolder()
        let log = try EventLog.inMemory(appVersion: Self.appVersion)
        for index in 0..<200 { log.record(Numbered(caller: 0, index: index)) }
        let export = try await log.export(to: folder.url)
        #expect(export.eventCount == 200)
        let lines = try String(contentsOf: export.fileURL, encoding: .utf8).split(separator: "\n")
        #expect(lines.count == 201)
    }

    @Test func aSecondExportInTheSameSecondReplacesTheFirstFile() async throws {
        let folder = try TemporaryFolder()
        let log = try EventLog.inMemory(appVersion: Self.appVersion, now: TestClock().now)
        log.record(Versioned())
        let first = try await log.export(to: folder.url)
        log.record(Versioned())
        let second = try await log.export(to: folder.url)
        #expect(second.fileURL == first.fileURL)
        #expect(try folder.fileNames() == ["grimoire-usage-events-20261208T101500Z.jsonl"])
        #expect(second.eventCount == 2)
        let lines = try String(contentsOf: second.fileURL, encoding: .utf8).split(separator: "\n")
        #expect(lines.count == 3)
    }

    @Test func exportWritesTheHeaderAndOneLinePerEventAsTheDesignsExample() async throws {
        let folder = try TemporaryFolder()
        let clock = TestClock()
        let log = try EventLog.inMemory(appVersion: Self.appVersion, now: clock.now)
        let session = UUID(uuidString: "5d2c9a7e-8b14-4f63-a0e2-7c3b9f1d6e02")!
        let events = [
            PendingEvent(
                id: UUID(uuidString: "0b6f5c1e-3f0a-4d6e-9a51-2c8f7e4d1a01")!, name: "app_opened",
                occurredAt: Date(timeIntervalSince1970: 1_796_724_900.120), sessionID: session, schemaVersion: 1,
                payload: #"{"cold_start":true,"new_session":true}"#),
            PendingEvent(
                id: UUID(uuidString: "9e4a2b7c-1d8f-4c35-b6a0-3f5e8d2c7b03")!, name: "tab_selected",
                occurredAt: Date(timeIntervalSince1970: 1_796_724_905), sessionID: session, schemaVersion: 1,
                payload: #"{"tab":"search"}"#),
        ]
        for event in events { log.store.write(event) }
        clock.set(Date(timeIntervalSince1970: 1_796_724_930))   // 2026-12-08T10:15:30Z

        let export = try await log.export(to: folder.url)
        #expect(export.eventCount == 2)
        #expect(export.fileURL.lastPathComponent == "grimoire-usage-events-20261208T101530Z.jsonl")
        #expect(export.fileURL.deletingLastPathComponent().standardizedFileURL == folder.url.standardizedFileURL)
        let golden = try #require(Bundle.module.url(forResource: "usage-events-export", withExtension: "jsonl"))
        #expect(try Data(contentsOf: export.fileURL) == Data(contentsOf: golden))
    }

    @Test func anEmptyLogExportsOnlyTheHeader() async throws {
        let folder = try TemporaryFolder()
        let log = try EventLog.inMemory(appVersion: Self.appVersion, now: TestClock().now)
        let export = try await log.export(to: folder.url)
        #expect(export.eventCount == 0)
        let text = try String(contentsOf: export.fileURL, encoding: .utf8)
        #expect(text == #"{"app_version":"0.1.0 (1)","event_count":0,"exported_at":"2026-12-08T10:15:00Z","format":"grimoire-usage-events","version":1}"# + "\n")
    }

    @Test func aWriteFailureIsCountedAndNeverThrown() async throws {
        let folder = try TemporaryFolder()
        let url = folder.url.appending(path: "events.sqlite")
        let log = try EventLog(url: url, appVersion: Self.appVersion)
        var holdsTheLock = Configuration()
        holdsTheLock.allowsUnsafeTransactions = true                 // the transaction spans two accesses
        let other = try DatabaseQueue(path: url.path, configuration: holdsTheLock)
        try await other.writeWithoutTransaction { try $0.execute(sql: "BEGIN EXCLUSIVE") }

        log.record(Versioned())                              // the drain task's write is refused: database is locked
        await log.flush()
        #expect(await log.writeFailures == 1)

        try await other.writeWithoutTransaction { try $0.execute(sql: "COMMIT") }
        try other.close()
        log.record(Versioned())
        await log.flush()
        #expect(await log.writeFailures == 1)
        #expect(try await log.count() == 1)
    }

    @Test func eventsSurviveReopeningTheFile() async throws {
        let folder = try TemporaryFolder()
        let url = folder.url.appending(path: "events.sqlite")
        do {
            let log = try EventLog(url: url, appVersion: Self.appVersion)
            for index in 0..<3 { log.record(Numbered(caller: 0, index: index)) }
            await log.flush()
            try log.store.queue.close()
        }
        let reopened = try EventLog(url: url, appVersion: Self.appVersion)
        #expect(try await reopened.count() == 3)
        reopened.record(Numbered(caller: 0, index: 3))
        await reopened.flush()
        #expect(try await reopened.events(limit: 10).map(\.seq) == [4, 3, 2, 1])
    }
}

// The events table and its open (design, Interfaces, `events.sqlite`, Migration `0001_events`).
struct EventStoreOpenTests {
    private static func tableMigration(_ identifier: String) -> EventMigration {
        EventMigration(identifier: identifier) { db in
            try db.execute(sql: "CREATE TABLE later (value INTEGER NOT NULL) STRICT")
        }
    }

    private static let failing = EventMigration(identifier: "0002_failing") { db in
        try db.execute(sql: "CREATE TABLE half_done (value INTEGER) STRICT")
        try db.execute(sql: "INSERT INTO no_such_table VALUES (1)")
    }

    @Test func theMigrationListHoldsOnly0001Events() {
        #expect(EventLogMigrations.all.map(\.identifier) == ["0001_events"])
    }

    @Test func aNewFileIsInWALModeBeforeItsFirstMigration() throws {
        let folder = try TemporaryFolder()
        let seen = Mutex<String?>(nil)
        let probe = EventMigration(identifier: "0001_probe") { db in
            let mode = try String.fetchOne(db, sql: "PRAGMA journal_mode")
            seen.withLock { $0 = mode }
        }
        _ = try EventLog.openQueue(url: folder.url.appending(path: "events.sqlite"), migrations: [probe])
        #expect(seen.withLock { $0 } == "wal")
    }

    @Test func aStoreWithAnUnknownMigrationIsRefusedAndLeftUnchanged() async throws {
        let folder = try TemporaryFolder()
        let url = folder.url.appending(path: "events.sqlite")
        do {
            let queue = try EventLog.openQueue(url: url, migrations: EventLogMigrations.all + [Self.tableMigration("9990_newer")])
            let log = EventLog(queue: queue, appVersion: "9.0.0 (9)", cap: .standard, now: { Date() })
            log.record(Versioned())
            await log.flush()
            try queue.close()
        }
        let before = try folder.snapshot()
        #expect(throws: EventLogError.newerSchema) { try EventLog(url: url, appVersion: EventLogTests.appVersion) }
        try #expect(folder.snapshot() == before)
    }

    @Test func aFileThatIsNotSQLiteIsRefusedAndLeftUnchanged() throws {
        let folder = try TemporaryFolder()
        let url = folder.url.appending(path: "events.sqlite")
        let bytes = Data(String(repeating: "This is not an SQLite database.\n", count: 256).utf8)
        try bytes.write(to: url)
        #expect(throws: EventLogError.unreadable) { try EventLog(url: url, appVersion: EventLogTests.appVersion) }
        #expect(try Data(contentsOf: url) == bytes)
        try #expect(folder.fileNames() == ["events.sqlite"])
    }

    @Test func aFailingPendingMigrationIsRefusedAndLeavesTheFileUnchanged() async throws {
        let folder = try TemporaryFolder()
        let url = folder.url.appending(path: "events.sqlite")
        do {
            let log = try EventLog(url: url, appVersion: EventLogTests.appVersion)
            log.record(Versioned())
            await log.flush()
            try log.store.queue.close()
        }
        let before = try folder.snapshot()
        #expect(throws: EventLogError.unreadable) {
            try EventLog.openQueue(url: url, migrations: EventLogMigrations.all + [Self.failing])
        }
        try #expect(folder.snapshot() == before)
    }

    @Test func aNewFileWhoseMigrationFailsIsKeptAndOpensLater() async throws {
        let folder = try TemporaryFolder()
        let url = folder.url.appending(path: "events.sqlite")
        #expect(throws: EventLogError.unreadable) {
            try EventLog.openQueue(url: url, migrations: EventLogMigrations.all + [Self.failing])
        }
        #expect(FileManager.default.fileExists(atPath: url.path))
        let log = try EventLog(url: url, appVersion: EventLogTests.appVersion)
        #expect(try await log.count() == 0)
    }

    @Test func aWALStoreWithoutItsSidecarsOpens() async throws {
        let folder = try TemporaryFolder()
        let url = folder.url.appending(path: "events.sqlite")
        do {
            let queue = try EventLog.openQueue(url: url, migrations: EventLogMigrations.all)
            let log = EventLog(queue: queue, appVersion: EventLogTests.appVersion, cap: .standard, now: { Date() })
            log.record(Versioned())
            await log.flush()
            try queue.close()
        }
        for suffix in ["-wal", "-shm"] where FileManager.default.fileExists(atPath: url.path + suffix) {
            try FileManager.default.removeItem(atPath: url.path + suffix)
        }
        try #require(folder.fileNames() == ["events.sqlite"])
        let log = try EventLog(url: url, appVersion: EventLogTests.appVersion)
        #expect(try await log.count() == 1)
    }

    // Each CHECK in 0001_events refuses its bad value.
    @Test(arguments: [
        ("id", "'short'"),
        ("name", "''"),
        ("name", "'\(String(repeating: "n", count: 65))'"),
        ("session_id", "'short'"),
        ("schema_version", "0"),
        ("payload", "'not json'"),
        ("payload", "'[1,2]'"),
        ("payload", "'{\"k\":\"\(String(repeating: "v", count: 505))\"}'"),   // 513 bytes
    ])
    func eachCheckRefusesItsBadValue(column: String, value: String) throws {
        let queue = try DatabaseQueue()
        try EventLog.migrator(for: EventLogMigrations.all).migrate(queue)
        var values = [
            "id": "'\(UUID().uuidString.lowercased())'", "name": "'probe'", "occurred_at": "'2026-12-08T10:15:00.000Z'",
            "app_version": "'0.1.0 (1)'", "session_id": "'\(UUID().uuidString.lowercased())'", "schema_version": "1",
            "payload": "'{}'",
        ]
        let columns = values.keys.sorted()
        let insert = { (values: [String: String]) in
            "INSERT INTO events (\(columns.joined(separator: ", "))) VALUES (\(columns.map { values[$0]! }.joined(separator: ", ")))"
        }
        try queue.write { try $0.execute(sql: insert(values)) }
        values["id"] = "'\(UUID().uuidString.lowercased())'"
        values[column] = value
        #expect(throws: DatabaseError.self) { try queue.write { try $0.execute(sql: insert(values)) } }
    }

    @Test func aPayloadOfFiveHundredTwelveBytesIsAccepted() throws {
        let queue = try DatabaseQueue()
        try EventLog.migrator(for: EventLogMigrations.all).migrate(queue)
        let payload = "{\"k\":\"\(String(repeating: "v", count: 504))\"}"
        #expect(payload.utf8.count == 512)
        try queue.write { db in
            try db.execute(
                sql: """
                    INSERT INTO events (id, name, occurred_at, app_version, session_id, schema_version, payload)
                    VALUES (?, 'probe', '2026-12-08T10:15:00.000Z', '0.1.0 (1)', ?, 1, ?)
                    """,
                arguments: [UUID().uuidString.lowercased(), UUID().uuidString.lowercased(), payload])
        }
    }
}

/// A folder under the temporary directory, removed when the value is released.
final class TemporaryFolder {
    let url: URL

    init() throws {
        url = FileManager.default.temporaryDirectory.appending(path: "GrimoireEventsTests-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
    }

    deinit { try? FileManager.default.removeItem(at: url) }

    func fileNames() throws -> [String] {
        try FileManager.default.contentsOfDirectory(atPath: url.path).sorted()
    }

    /// Every file's bytes by name, except SQLite's `-shm` shared-memory index, which holds no
    /// data and which any connection, even a read-only one, may rewrite.
    func snapshot() throws -> [String: Data] {
        var files: [String: Data] = [:]
        for name in try fileNames() where !name.hasSuffix("-shm") {
            files[name] = try Data(contentsOf: url.appending(path: name))
        }
        return files
    }
}
