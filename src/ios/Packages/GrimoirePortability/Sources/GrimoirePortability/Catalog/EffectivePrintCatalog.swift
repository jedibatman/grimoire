// The app's print catalog: the bundled catalog's identity with the refresh overlay's finishes,
// the ones the collection's add and edit rules use too (design, Decision 1).
import Foundation
import GRDB
import GrimoireData

public struct EffectivePrintCatalog: PrintCatalog {
    /// How many values one `IN (…)` read binds.
    private static let chunkSize = 500

    private let catalog: EffectiveCatalog

    public init(_ catalog: EffectiveCatalog) {
        self.catalog = catalog
    }

    public func prints(ids: Set<UUID>) async throws -> [UUID: PrintFacts] {
        try await facts(ids, finishes: \.availableFinishes)
    }

    public func prints(setCodes: Set<String>) async throws -> [PrintFacts] {
        guard let store = catalog.catalog, !setCodes.isEmpty else { return [] }
        let wanted = Set(setCodes.map { ExactText(TextCase.upper($0)) })
        let ids = try await store.database.read { db in
            // Compared here, because SQLite's own upper case knows ASCII only.
            let codes = try String.fetchAll(db, sql: "SELECT code FROM sets").filter { wanted.contains(ExactText(TextCase.upper($0))) }
            return try Self.rows(db, "SELECT id FROM prints WHERE set_code IN", codes).map { try Self.id($0[0]) }
        }
        return Array(try await prints(ids: Set(ids)).values)
    }

    public func basePrints(ids: Set<UUID>) async throws -> [UUID: PrintFacts] {
        try await facts(ids, finishes: \.base.availableFinishes)
    }

    public func applyingOverlay(to base: [UUID: PrintFacts], in db: Database) throws -> [UUID: PrintFacts] {
        let finishes = try catalog.availableFinishes(base: base.mapValues(\.finishes), in: db)
        return base.mapValues { $0.with(finishes: finishes[$0.id] ?? $0.finishes) }
    }

    private func facts(_ ids: Set<UUID>, finishes: (EffectivePrint) -> [Finish]) async throws -> [UUID: PrintFacts] {
        guard let store = catalog.catalog, !ids.isEmpty else { return [:] }
        let prints = try await catalog.prints(ids: ids)
        let cards = try await Self.cardNames(of: Set(prints.values.map(\.base.oracleID)), in: store)
        return try prints.mapValues { print in
            guard let names = cards[print.base.oracleID] else { throw CatalogStoreError.unreadable }
            return PrintFacts(
                id: print.id, oracleID: print.base.oracleID, name: print.base.name, oracleName: names.oracle, faceNames: names.faces,
                setCode: TextCase.upper(print.base.setCode), collectorNumber: print.base.collectorNumber, finishes: finishes(print))
        }
    }

    // Names by card, never one read per print

    private typealias CardNames = (oracle: String, faces: [String])

    private static func cardNames(of oracleIDs: Set<UUID>, in store: CatalogStore) async throws -> [UUID: CardNames] {
        let texts = oracleIDs.map(CopyID.text)
        return try await store.database.read { db in
            var names: [UUID: CardNames] = Dictionary(minimumCapacity: texts.count)
            for row in try rows(db, "SELECT id, name FROM oracle_cards WHERE id IN", texts) {
                names[try id(row[0])] = (oracle: row[1], faces: [])
            }
            let faces = try rows(
                db, "SELECT c.id, f.name FROM oracle_cards c JOIN oracle_faces f ON f.oracle_key = c.key WHERE c.id IN", texts,
                "ORDER BY f.oracle_key, f.face_index")
            for row in faces { names[try id(row[0])]?.faces.append(row[1]) }
            return names
        }
    }

    /// The rows of `<select> (<values>) <order>`, read a chunk of the values at a time.
    private static func rows(_ db: Database, _ select: String, _ values: [String], _ order: String = "") throws -> [Row] {
        var rows: [Row] = []
        for start in stride(from: 0, to: values.count, by: chunkSize) {
            let chunk = values[start..<min(start + chunkSize, values.count)]
            let placeholders = repeatElement("?", count: chunk.count).joined(separator: ", ")
            rows += try Row.fetchAll(db, sql: "\(select) (\(placeholders)) \(order)", arguments: StatementArguments(chunk))
        }
        return rows
    }

    private static func id(_ text: String) throws -> UUID {
        guard let id = CopyID.parse(text) else { throw CatalogStoreError.unreadable }
        return id
    }
}

extension PrintFacts {
    fileprivate func with(finishes: [Finish]) -> PrintFacts {
        PrintFacts(
            id: id, oracleID: oracleID, name: name, oracleName: oracleName, faceNames: faceNames, setCode: setCode,
            collectorNumber: collectorNumber, finishes: finishes)
    }
}
