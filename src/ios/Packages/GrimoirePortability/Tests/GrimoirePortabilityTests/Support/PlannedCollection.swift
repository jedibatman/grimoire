// What a plan leaves, worked out on plain copies: the outcome the cases expect, with no database.
import Foundation
import GrimoireData
@testable import GrimoirePortability

extension BackupPlan {
    /// The copies after an apply of this plan to `copies`, those with no restored id under new ones.
    func applied(to copies: [Copy]) throws -> [Copy] {
        guard complete else { throw FixtureError("An incomplete plan is never applied") }
        var stored = Dictionary(uniqueKeysWithValues: copies.map { ($0.id, $0) })
        for id in deletions {
            guard stored.removeValue(forKey: id) != nil else { throw FixtureError("\(id) is deleted but not stored") }
        }
        for row in rows {
            switch row.action {
            case .create, .update:
                guard var copy = row.written else { throw FixtureError("Row \(row.index) writes nothing") }
                copy.id = row.restoredCopyID ?? UUID()
                guard (stored.updateValue(copy, forKey: copy.id) == nil) == (row.action == .create) else {
                    throw FixtureError("Row \(row.index) is \(row.action) against the wrong copies")
                }
            case .unchanged, .keptNewer, .skipped:
                guard row.written == nil else { throw FixtureError("Row \(row.index) is \(row.action) but writes a copy") }
            }
        }
        return Array(stored.values)
    }

    /// The marker the phone follows after an apply of this plan.
    var accountAfter: UUID? {
        switch accountChange {
        case .keeps: boundAccount
        case .binds, .moves: header?.account
        case .unbinds: nil
        }
    }
}
