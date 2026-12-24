// Reads `copies` row by row from its raw columns: `Copy`'s own record decoding is several times
// slower, and a whole collection need not be in memory at once.
import Foundation
import GRDB
import GrimoireData

/// A stored value that this app never writes and cannot read; names only where it is.
struct UnreadableStoredValue: Error, Equatable {
    let column: String
}

enum StoredCopies {
    static func count(_ db: Database) throws -> Int {
        try Int.fetchOne(db, sql: "SELECT count(*) FROM copies") ?? 0
    }

    /// Every copy as it is stored, in `CopyID.ordered` order.
    static func all(_ db: Database) throws -> [Copy] {
        var copies: [Copy] = []
        copies.reserveCapacity(try count(db))
        try forEach(db) { copies.append($0) }
        return copies
    }

    /// Gives `body` every copy as it is stored, in `CopyID.ordered` order: ids are stored in
    /// lower case, and SQLite compares text by its bytes. Throws at the first row it cannot read.
    static func forEach(_ db: Database, _ body: (Copy) throws -> Void) throws {
        let rows = try Row.fetchCursor(db, sql: """
            SELECT id, game, name, set_code, collector_number, catalog_print_id, finish, condition, notes,
              inserted_at, updated_at
            FROM copies ORDER BY id
            """)
        while let row = try rows.next() {
            try body(copy(row))
        }
    }

    private static func copy(_ row: Row) throws -> Copy {
        func value<Value>(_ column: String, _ index: Int, _ parse: (String) -> Value?) throws -> Value {
            guard let value = parse(row[index]) else { throw UnreadableStoredValue(column: column) }
            return value
        }
        return Copy(
            id: try value("id", 0, CopyID.parse), game: row[1], name: row[2], setCode: row[3], collectorNumber: row[4],
            catalogPrintID: row.hasNull(atIndex: 5) ? nil : try value("catalog_print_id", 5, CopyID.parse),
            finish: try value("finish", 6, Finish.init(rawValue:)),
            condition: try value("condition", 7, Condition.init(rawValue:)), notes: row[8],
            insertedAt: try value("inserted_at", 9, Timestamp.date(from:)),
            updatedAt: try value("updated_at", 10, Timestamp.date(from:)))
    }
}
