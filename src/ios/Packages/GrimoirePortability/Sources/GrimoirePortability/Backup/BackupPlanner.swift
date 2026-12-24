// Plans what an import of a read backup would do to the phone's copies (design, Decisions 7 and
// 16; change add-collection-backup-format's design, "Row Warnings" and "Row Actions"). Pure: the
// caller gives the catalog's prints, the stored copies, the followed account, and the clock.
import Foundation
import GrimoireData

public enum BackupPlanner {
    /// How far past the phone's clock a copy may have changed before it warns.
    private static let futureTolerance: TimeInterval = 24 * 60 * 60

    /// `prints` holds every print the rows name that the catalog resolves; an id absent from it is
    /// unresolved and kept as written.
    public static func plan(
        _ document: BackupDocument, mode: BackupMode, boundAccount: UUID?, prints: [UUID: PrintFacts], current: [Copy], now: Date
    ) -> BackupPlan {
        let match = document.header.map { accountMatch(file: $0.account, bound: boundAccount) }

        // A merge of another account's file knows no stored copy and uses none of the file's ids.
        let usesFreshIDs = mode == .merge && match == .other
        let stored = usesFreshIDs ? [:] : Dictionary(current.map { ($0.id, $0) }) { first, _ in first }
        let latest = now.addingTimeInterval(futureTolerance)
        let rows = document.rows.map { row in
            plan(row, mode: mode, stored: row.copyID.flatMap { stored[$0] }, usesFreshID: usesFreshIDs, prints: prints, latest: latest)
        }

        var counts: [BackupRowAction: Int] = [:]
        for row in rows { counts[row.action, default: 0] += 1 }
        let skipped = counts[.skipped, default: 0]
        let fileIssue: BackupFileIssue? = if let issue = document.fileIssue {
            issue
        } else {
            switch mode {
            case .merge: skipped == rows.count ? .noImportableCopies : nil
            case .replace: skipped > 0 ? .rowErrorsBlockReplace : nil
            }
        }

        // Only a complete replace deletes, so a skipped row never becomes a deletion.
        var deletions: [UUID] = []
        if mode == .replace, fileIssue == nil {
            let named = Set(rows.compactMap(\.restoredCopyID))
            deletions = CopyID.ordered(current.lazy.map(\.id).filter { !named.contains($0) })
        }
        let writes = counts[.create, default: 0] + counts[.update, default: 0] > 0
        return BackupPlan(
            mode: mode, complete: fileIssue == nil, header: document.header, boundAccount: boundAccount, accountMatch: match,
            accountChange: fileIssue == nil
                ? accountChange(mode, file: document.header?.account, bound: boundAccount, writes: writes) : .keeps,
            fileIssue: fileIssue, fileIssueDetails: document.fileIssueDetails, rows: rows, deletions: deletions,
            totals: BackupTotals(
                copiesRead: document.copiesRead, copiesToCreate: counts[.create, default: 0],
                copiesToUpdate: counts[.update, default: 0], copiesUnchanged: counts[.unchanged, default: 0],
                copiesKeptNewer: counts[.keptNewer, default: 0], copiesSkipped: skipped, copiesToDelete: deletions.count))
    }

    // The followed account

    private static func accountMatch(file: UUID?, bound: UUID?) -> BackupAccountMatch {
        guard let file else { return .noAccount }
        return bound == nil || bound == file ? .same : .other
    }

    /// What an apply does to the followed account: a replace takes the file's, and a merge that
    /// writes a copy gives one to a phone that follows none.
    private static func accountChange(_ mode: BackupMode, file: UUID?, bound: UUID?, writes: Bool) -> BackupAccountChange {
        if file == bound { return .keeps }
        switch mode {
        case .merge: return bound == nil && writes ? .binds : .keeps
        case .replace:
            if file == nil { return .unbinds }
            return bound == nil ? .binds : .moves
        }
    }

    // Rows

    private static func plan(
        _ row: BackupReadRow, mode: BackupMode, stored: Copy?, usesFreshID: Bool, prints: [UUID: PrintFacts], latest: Date
    ) -> BackupPlannedRow {
        guard let copy = row.copy else {
            return BackupPlannedRow(
                index: row.index, copyID: row.copyID, action: .skipped, restoredCopyID: nil, written: nil, error: row.error, warnings: [])
        }
        var warnings: [BackupRowIssue] = []
        func warn(_ warning: BackupRowWarning, _ details: [String: String] = [:]) {
            warnings.append(BackupRowIssue(warning: warning, details: details))
        }

        var written = copy
        if let printID = copy.catalogPrintID {
            if let print = prints[printID] {
                written = withIdentity(of: print, copy)
                let differing = differingIdentity(copy, written)
                if !differing.isEmpty { warn(.identityFromCatalog, ["fields": differing.joined(separator: ",")]) }
                if copy.finish != .unknown, !print.finishes.isEmpty, !print.finishes.contains(copy.finish) { warn(.finishNotOffered) }
            } else {
                warn(.printNotInCatalog)
            }
        }
        if copy.updatedAt > latest { warn(.futureTimestamp) }

        let action: BackupRowAction
        if let stored {
            let isSame = written.isSame(as: stored)
            switch mode {
            case .replace: action = isSame ? .unchanged : .update
            case .merge where stored.updatedAt < written.updatedAt: action = .update
            case .merge where stored.updatedAt > written.updatedAt: action = .keptNewer
            case .merge:
                action = .unchanged
                if !isSame { warn(.sameTimeDiffers) }
            }
            if action == .update, written.catalogPrintID == nil, let removed = stored.catalogPrintID {
                warn(.printLinkRemoved, ["storedPrintId": CopyID.text(removed)])
            }
        } else {
            action = .create
        }
        return BackupPlannedRow(
            index: row.index, copyID: row.copyID, action: action, restoredCopyID: usesFreshID ? nil : copy.id,
            written: action == .create || action == .update ? written : nil, error: nil, warnings: warnings)
    }

    /// The copy with the print's name, set code, and collector number, normalized as `Copy` stores
    /// them, so that the plan holds exactly what the database will.
    private static func withIdentity(of print: PrintFacts, _ copy: Copy) -> Copy {
        var copy = copy
        copy.name = print.name
        copy.setCode = print.setCode
        copy.collectorNumber = print.collectorNumber
        return copy.normalized()
    }

    /// The identity members that differ, by the names the file gives them.
    private static func differingIdentity(_ a: Copy, _ b: Copy) -> [String] {
        var names: [String] = []
        if !PortabilityText.isSame(a.name, b.name) { names.append("name") }
        if !PortabilityText.isSame(a.setCode, b.setCode) { names.append("set_code") }
        if !PortabilityText.isSame(a.collectorNumber, b.collectorNumber) { names.append("collector_number") }
        return names
    }
}
