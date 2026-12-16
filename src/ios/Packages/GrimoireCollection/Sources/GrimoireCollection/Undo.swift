// Exact add Undo (design, Decision 16, and `collection-management` "Exact Add Undo"): in one
// transaction, delete each listed copy whose `updated_at` still equals its `inserted_at`. Every
// change to a copy moves `updated_at` past `inserted_at` (Timestamps), so an edited copy is
// kept. Undo reads no print, so it works without a catalog and removes an untouched copy whose
// print is not in this catalog.
import Foundation
import GRDB

extension CollectionService {
    /// Removes the untouched copies among `copyIDs` (each id counted once) and answers how many
    /// were removed, kept as changed since the add, and missing. No other copy is touched.
    public func undoAdd(copyIDs: [UUID]) async throws -> UndoOutcome {
        var seen = Set<UUID>()
        let ids = copyIDs.filter { seen.insert($0).inserted }
        guard !ids.isEmpty else { return UndoOutcome(removed: 0, changed: 0, missing: 0) }
        return try await user.writer.write { db in
            let read = try db.cachedStatement(sql: "SELECT updated_at = inserted_at FROM copies WHERE id = ?")
            let delete = try db.cachedStatement(sql: "DELETE FROM copies WHERE id = ? AND updated_at = inserted_at")
            var removed = 0, changed = 0, missing = 0
            for id in ids {
                switch try Bool.fetchOne(read, arguments: [CopyRows.text(id)]) {
                case nil:
                    missing += 1
                case false?:
                    changed += 1
                case true?:
                    try delete.execute(arguments: [CopyRows.text(id)])
                    removed += 1
                }
            }
            return UndoOutcome(removed: removed, changed: changed, missing: missing)
        }
    }
}
