// The one writer of changed copies (design, Decision 13, and `collection-management` "Exact Add
// Undo"): every write that changes a copy sets `updated_at` to the later of now and the copy's
// `inserted_at` plus one second, as the web's `GREATEST(@now, inserted_at + interval '1 second')`.
// Exact Undo takes a copy whose `updated_at` equals its `inserted_at` for untouched, so an edit in
// the add's own second must still move `updated_at`. UpdatedAtInvariantTests fails when any other
// source in this package updates `copies`.
import Foundation
import GRDB
import GrimoireData

enum Timestamps {
    /// Writes `fields` as given to each copy in `ids`, and sets its `updated_at` to the later of
    /// `now` (whole seconds) and its stored `inserted_at` plus one second. Both texts have
    /// `Timestamp`'s fixed form, so SQLite's text `max` is the later time. The caller normalizes
    /// the values it changes and keeps the rest as stored, as the web does.
    static func rewriteCopies(_ db: Database, ids: [UUID], with fields: CopyFields, now: Date) throws {
        let statement = try db.cachedStatement(sql: """
            UPDATE copies
            SET game = ?, name = ?, set_code = ?, collector_number = ?, catalog_print_id = ?, finish = ?,
              condition = ?, notes = ?,
              updated_at = max(?, strftime('%Y-%m-%dT%H:%M:%SZ', inserted_at, '+1 second'))
            WHERE id = ?
            """)
        let values = fields.columnValues
        let nowText = Timestamp.string(from: now)
        for id in ids {
            try statement.execute(arguments: StatementArguments(values) + [nowText, CopyRows.text(id)])
        }
    }
}
