// The effective prints a change validates against (design, Decision 13). `EffectiveCatalog`
// reads asynchronously, outside the user database's write transaction, so a change reads the
// prints it needs first and then re-reads its copies inside the transaction. When a copy read
// there names a print that was not looked up (another change committed in between), the
// transaction rolls back and the change runs again with that print too.
import Foundation
import GRDB
import GrimoireData

/// Effective prints read before a change's transaction, and every id looked up.
struct ResolvedPrints: Sendable {
    let prints: [UUID: EffectivePrint]
    let lookedUp: Set<UUID>

    /// The print, or nil when the catalog lacks it. Throws `UnresolvedPrint` for an id not looked up.
    func print(_ id: UUID) throws -> EffectivePrint? {
        guard lookedUp.contains(id) else { throw UnresolvedPrint(id: id) }
        return prints[id]
    }
}

/// A print id a change's transaction needs and did not look up; the change runs again.
struct UnresolvedPrint: Error { let id: UUID }

extension CollectionService {
    /// Looks up `needed`, then runs `body` in one write transaction. When `body` throws
    /// `UnresolvedPrint`, nothing is written and it runs again with that print looked up too.
    /// Each rerun follows a commit that linked a copy to a print not yet looked up, and adds
    /// that print, so a rerun is rare and the loop ends.
    func withResolvedPrints<T: Sendable>(
        _ needed: Set<UUID>, _ body: @escaping @Sendable (Database, ResolvedPrints) throws -> T
    ) async throws -> T {
        var resolved = ResolvedPrints(prints: [:], lookedUp: [])
        var needed = needed
        while true {
            let missing = needed.subtracting(resolved.lookedUp)
            if !missing.isEmpty {
                let found = try await catalog.prints(ids: missing)
                resolved = ResolvedPrints(
                    prints: resolved.prints.merging(found) { $1 }, lookedUp: resolved.lookedUp.union(missing))
            }
            let current = resolved
            do {
                return try await user.writer.write { db in try body(db, current) }
            } catch let unresolved as UnresolvedPrint {
                needed.insert(unresolved.id)
            }
        }
    }

    /// The group whose eight fields are `fields`, read in the transaction, answered under `id`.
    func answer(_ db: Database, _ fields: CopyFields, prints: ResolvedPrints, addressedBy id: UUID) throws -> CollectionGroup {
        let rows = try CopyRows.group(db, of: fields)
        let print = try fields.catalogPrintID.flatMap { try prints.print($0) }
        guard let group = Grouping.groups(
            copies: rows, prints: print.map { [$0.id: $0] } ?? [:], catalogAvailable: catalog.isCatalogAvailable
        ).first else { throw CollectionError.notFound }
        return group.addressed(by: id)
    }
}
