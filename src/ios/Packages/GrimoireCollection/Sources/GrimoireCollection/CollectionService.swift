// The collection over user.sqlite's copies and the effective catalog (design, Decisions 11 to
// 16): the snapshot the Collection screen shows, and a signal after each change to it. The
// changes, the add path, Undo, and owned counts are in the files beside this one.
import Foundation
import GRDB
import GrimoireData

public final class CollectionService: Sendable {
    let user: UserDatabase
    let catalog: EffectiveCatalog
    let now: @Sendable () -> Date
    let newID: @Sendable () -> UUID
    let ownedIndex: OwnedCountIndex

    public init(
        user: UserDatabase, catalog: EffectiveCatalog,
        now: @escaping @Sendable () -> Date = { Date() },
        newID: @escaping @Sendable () -> UUID = { UUID() }
    ) {
        self.user = user
        self.catalog = catalog
        self.now = now
        self.newID = newID
        ownedIndex = OwnedCountIndex(user: user, catalog: catalog)
    }

    /// Reads every copy and the effective prints of their print ids, then groups, values,
    /// searches, filters, and sorts in memory. Totals describe the whole collection.
    public func snapshot(_ query: CollectionQuery) async throws -> CollectionSnapshot {
        let copies = try await user.writer.read { db in try Self.fetchCopies(db) }
        let prints = try await catalog.prints(ids: Set(copies.compactMap(\.catalogPrintID)))
        let groups = Grouping.groups(copies: copies, prints: prints, catalogAvailable: catalog.isCatalogAvailable)
        let needle = query.searchNeedle
        let matching = groups.filter { group in
            query.filters(group) && (needle.map { CollectionQuery.matches(group, needle: $0) } ?? true)
        }
        return CollectionSnapshot(
            groups: Ordering.sorted(matching, by: query.sort), totals: CollectionTotals(groups),
            matchingGroupCount: matching.count)
    }

    /// Every copy, or those matching the SQL condition `filter`, decoded column by column as
    /// `Copy`'s record decoding does: at 25,000 copies this is several times faster than the
    /// Codable path. A row the record could not decode throws `CopyRowError`.
    static func fetchCopies(_ db: Database, where filter: String? = nil, arguments: StatementArguments = []) throws -> [Copy] {
        var copies: [Copy] = []
        let rows = try Row.fetchCursor(db, sql: """
            SELECT id, game, name, set_code, collector_number, catalog_print_id, finish, condition, notes,
              inserted_at, updated_at
            FROM copies
            \(filter.map { "WHERE \($0)" } ?? "")
            """, arguments: arguments)
        while let row = try rows.next() {
            let printID: UUID?
            if let text = row[5] as String? {
                guard let id = UUID(uuidString: text) else { throw CopyRowError() }
                printID = id
            } else {
                printID = nil
            }
            guard let id = UUID(uuidString: row[0]), let finish = Finish(rawValue: row[6]),
                  let condition = Condition(rawValue: row[7]),
                  let insertedAt = Timestamp.date(from: row[9]), let updatedAt = Timestamp.date(from: row[10])
            else { throw CopyRowError() }
            copies.append(Copy(
                id: id, game: row[1], name: row[2], setCode: row[3], collectorNumber: row[4], catalogPrintID: printID,
                finish: finish, condition: condition, notes: row[8], insertedAt: insertedAt, updatedAt: updatedAt))
        }
        return copies
    }

    /// Yields after each commit that changes `copies` or `catalog_print_overlay`; a burst of
    /// commits the reader has not yet taken is held as one. The caller debounces before it
    /// rebuilds the snapshot. The observation stops when the stream's iteration ends.
    public func changes() -> AsyncStream<Void> {
        let (stream, continuation) = AsyncStream<Void>.makeStream(bufferingPolicy: .bufferingNewest(1))
        let observation = DatabaseRegionObservation(tracking: Table("copies"), Table("catalog_print_overlay"))
        let cancellable = observation.start(
            in: user.writer,
            onError: { _ in continuation.finish() },
            onChange: { _ in continuation.yield() })
        continuation.onTermination = { _ in cancellable.cancel() }
        return stream
    }
}

/// A `copies` row whose id, print id, finish, condition, or timestamps cannot be read.
struct CopyRowError: Error {}
