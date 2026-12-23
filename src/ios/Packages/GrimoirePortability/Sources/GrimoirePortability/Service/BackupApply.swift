// The apply of a previewed backup, on the user database's writer (design, Decisions 6, 7, 8, and
// 16). This code deletes and overwrites a collection: it writes only what a plan rebuilt under
// the write lock says, and only when that is the plan the owner saw.
import Foundation
import GRDB
import GrimoireData
import Synchronization

/// What an apply is about to do.
enum BackupApplyStep: Sendable, Equatable {
    case saveSafetyBackup(BackupFileStep), checkSafetyBackup(URL), nameSafetyBackup, synchronizeSafetyBackup
    case delete, update, create, followAccount, commit
}

enum BackupApplyError: Error, Equatable {
    /// The database wrote another number of rows than the plan has.
    case unexpectedChangeCount(expected: Int, found: Int)
    case accountNotFollowed
    case noFreshID
}

struct BackupApply: Sendable {
    private static let idsPerDelete = 500
    private static let copiesPerReport = 500
    /// How often a new id may turn out to be in use. A random one never is.
    private static let freshIDAttempts = 100

    /// What the plan is rebuilt from; taken to do that, so that its memory is free again before the writes.
    let file: Handoff<(document: BackupDocument, basePrints: [UUID: PrintFacts])>
    let preview: BackupPreview
    let catalog: any PrintCatalog
    let safetyBackups: SafetyBackups
    let now: @Sendable () -> Date
    let newID: @Sendable () -> UUID
    let progress: (@Sendable (PortabilityProgress) -> Void)?
    let before: @Sendable (BackupApplyStep) throws -> Void

    /// Runs outside a transaction and makes its own, so that it knows how that ended.
    func run(_ db: Database) throws -> BackupApplyOutcome {
        var outcome: BackupApplyOutcome?
        var safetyBackup: URL?
        var commitStarted = false
        do {
            // Takes the write lock at its start, so that nothing changes between the checks and the writes.
            try db.inTransaction(.immediate) {
                let current = try StoredCopies.all(db)
                let account = try FollowedAccount.read(db)
                if let refusal = try refusal(current, account, db) {
                    outcome = refusal
                    return .rollback
                }
                if preview.plan.mode == .replace {
                    do {
                        safetyBackup = try safetyBackups.save(current, account: account, at: Timestamp.wholeSeconds(now()), before: before)
                    } catch {
                        outcome = .safetyBackupFailed(String(describing: error))
                        return .rollback
                    }
                }
                try write(replacing: current, db)
                try before(.commit)
                outcome = .applied(applied(safetyBackup))
                commitStarted = true
                return .commit
            }
        } catch {
            if commitStarted {
                // The whole transaction may be in the -wal file even so, and then the next launch
                // would apply it. Emptying that file prevents it, unless a read still holds the
                // file or the disk fails again; so the safety backup stays in any case.
                _ = try? db.checkpoint(.truncate)
            } else if let safetyBackup {
                // Rolled back: the collection still is what the backup holds.
                safetyBackups.discard(safetyBackup)
            }
            throw error
        }
        // Committed: from here on nothing may fail the import.
        if let safetyBackup { safetyBackups.prune(keeping: safetyBackup) }
        return outcome!
    }

    /// Why the preview may not be applied to the `current` copies, or nil when it still holds.
    private func refusal(_ current: [Copy], _ account: UUID?, _ db: Database) throws -> BackupApplyOutcome? {
        guard let (document, basePrints) = file.take() else { preconditionFailure("An apply runs once") }
        let plan = BackupPlanner.plan(
            document, mode: preview.plan.mode, boundAccount: account,
            prints: try catalog.applyingOverlay(to: basePrints, in: db), current: current, now: preview.previewedAt)
        let digest = CollectionDigest.digest(current)
        let rebuilt = BackupPreview(plan: plan, previewedAt: preview.previewedAt, collectionDigest: digest)
        if digest != preview.collectionDigest || plan != preview.plan { return .stale(rebuilt) }
        return plan.complete ? nil : .incomplete(rebuilt)
    }

    /// Writes the previewed plan, which `refusal` found equal to the one rebuilt from `current`.
    private func write(replacing current: [Copy], _ db: Database) throws {
        let plan = preview.plan, totals = plan.totals
        var saving = Saving(total: totals.copiesToDelete + totals.copiesToUpdate + totals.copiesToCreate, progress: progress)

        for start in stride(from: 0, to: plan.deletions.count, by: Self.idsPerDelete) {
            try before(.delete)
            let ids = plan.deletions[start..<min(start + Self.idsPerDelete, plan.deletions.count)]
            let placeholders = repeatElement("?", count: ids.count).joined(separator: ", ")
            try db.execute(
                sql: "DELETE FROM copies WHERE id IN (\(placeholders))", arguments: StatementArguments(ids.map(CopyID.text)))
            try Self.checkChanges(ids.count, db)
            saving.add(ids.count)
        }

        var usedIDs = Set(current.map(\.id))
        usedIDs.formUnion(plan.rows.lazy.compactMap(\.copyID))
        func freshID() throws -> UUID {
            for _ in 0..<Self.freshIDAttempts {
                let id = newID()
                if usedIDs.insert(id).inserted { return id }
            }
            throw BackupApplyError.noFreshID
        }
        for action in [BackupRowAction.update, .create] {
            for row in plan.rows where row.action == action {
                guard let copy = try row.copyToWrite(newID: freshID) else { continue }
                if action == .update {
                    try before(.update)
                    try copy.update(db)
                } else {
                    try before(.create)
                    try copy.insert(db)
                }
                try Self.checkChanges(1, db)
                saving.add(1)
            }
        }

        // The counts the owner saw and is told are the ones written.
        guard saving.done == saving.total else {
            throw BackupApplyError.unexpectedChangeCount(expected: saving.total, found: saving.done)
        }

        if plan.accountChange != .keeps {
            try before(.followAccount)
            // Every other change follows what the file says, which is none when it unbinds.
            try FollowedAccount.write(plan.header?.account, in: db)
            guard try FollowedAccount.read(db) == plan.header?.account else { throw BackupApplyError.accountNotFollowed }
        }
    }

    /// Holds the last statement to the rows it was meant to change.
    private static func checkChanges(_ expected: Int, _ db: Database) throws {
        let found = db.changesCount
        guard found == expected else { throw BackupApplyError.unexpectedChangeCount(expected: expected, found: found) }
    }

    private func applied(_ safetyBackup: URL?) -> BackupApplied {
        let totals = preview.plan.totals
        return BackupApplied(
            copiesCreated: totals.copiesToCreate, copiesUpdated: totals.copiesToUpdate, copiesDeleted: totals.copiesToDelete,
            copiesUnchanged: totals.copiesUnchanged, copiesKeptNewer: totals.copiesKeptNewer, copiesSkipped: totals.copiesSkipped,
            safetyBackupURL: safetyBackup)
    }

    /// Reports the copies written, at 0 and then at least 500 apart.
    private struct Saving {
        let total: Int, progress: (@Sendable (PortabilityProgress) -> Void)?
        private(set) var done = 0
        private var reported = 0

        init(total: Int, progress: (@Sendable (PortabilityProgress) -> Void)?) {
            self.total = total
            self.progress = progress
            if total > 0 { report() }
        }

        mutating func add(_ count: Int) {
            done += count
            if done - reported >= copiesPerReport { report() }
        }

        private mutating func report() {
            reported = done
            progress?(PortabilityProgress(phase: .saving, done: done, total: total))
        }
    }
}

/// A value given to one taker, who then holds it alone.
final class Handoff<Value: Sendable>: Sendable {
    private let value: Mutex<Value?>
    init(_ value: Value) { self.value = Mutex(value) }
    func take() -> Value? {
        value.withLock { value in
            defer { value = nil }
            return value
        }
    }
}

extension BackupDocument {
    /// Every print id the file's valid rows name.
    var printIDs: Set<UUID> { Set(rows.lazy.compactMap(\.copy?.catalogPrintID)) }
}
