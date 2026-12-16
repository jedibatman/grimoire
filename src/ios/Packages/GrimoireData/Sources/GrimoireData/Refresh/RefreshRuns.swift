// The refresh run history, catalog_refresh_runs (migration 0011; change
// add-ios-catalog-and-collection, Decision 7 and Global Constraints): a row inserted when a
// run starts and finished when it ends, the 100 newest kept, and at launch an unfinished row
// (the app was killed) finished as `interrupted`. The newest finished row carries the
// back-off hour across a relaunch.
import Foundation
import GRDB

enum RefreshRuns {
    static let kept = 100

    /// A run's counts, as its row stores them.
    struct Counts: Sendable, Equatable {
        var requested = 0, updated = 0, notFound = 0
    }

    /// What launch clean-up leaves for the refresher to start from.
    struct Launch: Sendable {
        var newestFinished: (outcome: RefreshOutcome, finishedAt: Date)?
        var lastCompleted: (finishedAt: Date, updated: Int)?
    }

    /// Finishes every unfinished row as `interrupted` at `now`, then reads the newest finished
    /// row (by id: runs never overlap, so the last started is the last finished) and the
    /// newest `completed` one.
    static func launch(_ db: Database, now: Date) throws -> Launch {
        try db.execute(
            sql: "UPDATE catalog_refresh_runs SET finished_at = ?, outcome = 'interrupted' WHERE finished_at IS NULL",
            arguments: [Timestamp.string(from: now)])
        var launch = Launch()
        if let row = try Row.fetchOne(db, sql: """
            SELECT outcome, finished_at FROM catalog_refresh_runs WHERE finished_at IS NOT NULL ORDER BY id DESC LIMIT 1
            """),
            let outcome = (row["outcome"] as String?).flatMap(RefreshOutcome.init(rawValue:)),
            let finishedAt = (row["finished_at"] as String?).flatMap(Timestamp.date(from:))
        {
            launch.newestFinished = (outcome, finishedAt)
        }
        if let row = try Row.fetchOne(db, sql: """
            SELECT finished_at, updated FROM catalog_refresh_runs WHERE outcome = 'completed' ORDER BY id DESC LIMIT 1
            """),
            let finishedAt = (row["finished_at"] as String?).flatMap(Timestamp.date(from:))
        {
            launch.lastCompleted = (finishedAt, row["updated"])
        }
        return launch
    }

    /// Inserts an unfinished row for a run starting now, deletes the rows beyond the 100
    /// newest, and answers the new row's id.
    static func start(_ db: Database, trigger: RefreshTrigger, at startedAt: Date) throws -> Int64 {
        try db.execute(
            sql: "INSERT INTO catalog_refresh_runs (trigger, started_at) VALUES (?, ?)",
            arguments: [trigger.rawValue, Timestamp.string(from: startedAt)])
        let id = db.lastInsertedRowID
        try db.execute(
            sql: """
                DELETE FROM catalog_refresh_runs
                WHERE id NOT IN (SELECT id FROM catalog_refresh_runs ORDER BY id DESC LIMIT ?)
                """,
            arguments: [kept])
        return id
    }

    /// Stores the counts so far, in the transaction that writes a batch's overlay rows.
    static func record(_ db: Database, id: Int64, counts: Counts) throws {
        try db.execute(
            sql: "UPDATE catalog_refresh_runs SET requested = ?, updated = ?, not_found = ? WHERE id = ?",
            arguments: [counts.requested, counts.updated, counts.notFound, id])
    }

    /// Finishes the row with its outcome and final counts.
    static func finish(_ db: Database, id: Int64, outcome: RefreshOutcome, at finishedAt: Date, counts: Counts) throws {
        try db.execute(
            sql: """
                UPDATE catalog_refresh_runs SET finished_at = ?, outcome = ?, requested = ?, updated = ?, not_found = ?
                WHERE id = ?
                """,
            arguments: [Timestamp.string(from: finishedAt), outcome.rawValue, counts.requested, counts.updated,
                        counts.notFound, id])
    }
}
