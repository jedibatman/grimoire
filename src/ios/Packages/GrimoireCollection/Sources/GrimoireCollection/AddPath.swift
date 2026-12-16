// The one add path for every surface (design, Decision 14, and the spec's "Phone Copy Add
// Path"): 1 to 5,000 copies of one identity, or a batch of identities, at most 25,000 copies,
// in one transaction that adds all or nothing.
import Foundation
import GRDB
import GrimoireData

extension CollectionService {
    /// Adds `request.count` copies of one identity. Throws `CollectionError` and writes nothing
    /// when the add breaks a create rule or the catalog is unavailable.
    public func add(_ request: AddCopiesRequest) async throws -> AddCopiesResult {
        try await addBatch([request])[0]
    }

    /// Adds every request in one transaction: all of them, or, when any is refused, none. The
    /// answers are in request order; each group is read right after its own copies are added.
    public func addBatch(_ requests: [AddCopiesRequest]) async throws -> [AddCopiesResult] {
        guard catalog.isCatalogAvailable else { throw CollectionError.catalogUnavailable }
        guard !requests.isEmpty else { return [] }
        guard requests.allSatisfy({ CollectionLimits.copiesPerChange.contains($0.count) }) else {
            throw CollectionError.invalidCount
        }
        guard requests.reduce(0, { $0 + $1.count }) <= CollectionLimits.copiesPerBatch else {
            throw CollectionError.batchTooLarge
        }

        var needed = Set(requests.compactMap { request -> UUID? in
            if case let .print(id) = request.identity { id } else { nil }
        })
        let sourceIDs = requests.compactMap { request -> UUID? in
            if case let .sameAs(copyID) = request.identity { copyID } else { nil }
        }
        if !sourceIDs.isEmpty {
            needed.formUnion(try await user.writer.read { db in
                try sourceIDs.compactMap { try CopyRows.copy(db, id: $0)?.catalogPrintID }
            })
        }
        return try await withResolvedPrints(needed) { db, prints in
            try self.insert(db, requests, prints: prints)
        }
    }

    private func insert(_ db: Database, _ requests: [AddCopiesRequest], prints: ResolvedPrints) throws -> [AddCopiesResult] {
        let now = Timestamp.wholeSeconds(self.now())
        var results: [AddCopiesResult] = []
        results.reserveCapacity(requests.count)
        for request in requests {
            let (fields, fellBack) = try draft(db, request, prints: prints)
            try fields.checkLengths()
            let ids = (0..<request.count).map { _ in newID() }
            try CopyRows.insert(db, ids: ids, fields: fields, at: now)
            let group = try answer(db, fields, prints: prints, addressedBy: CopyRows.lowest(ids)!)
            results.append(AddCopiesResult(
                addedCopyIDs: CopyRows.sortedByText(ids), group: group,
                printCopyCount: try fields.catalogPrintID.map { try CopyRows.printCopyCount(db, printID: $0) },
                finish: fields.finish, finishFellBack: fellBack))
        }
        return results
    }

    /// The fields of a request's new copies and whether a preferred finish fell back.
    private func draft(
        _ db: Database, _ request: AddCopiesRequest, prints: ResolvedPrints
    ) throws -> (CopyFields, fellBack: Bool) {
        switch request.identity {
        case let .print(id):
            guard let print = try prints.print(id) else { throw CollectionError.printNotFound }
            let (finish, fellBack) = try Self.finish(request.finish, of: print)
            return (CopyFields.forPrint(print, finish: finish, condition: request.condition, notes: request.notes), fellBack)
        case let .sameAs(copyID):
            // The source copy's eight fields as stored, so the new copies join its group; the
            // request's finish, condition, and notes do not apply.
            guard let source = try CopyRows.copy(db, id: copyID) else { throw CollectionError.notFound }
            guard source.finish != .unknown else { throw CollectionError.unknownFinishNotAllowed }
            if source.game == "mtg" {
                guard let printID = source.catalogPrintID, let print = try prints.print(printID) else {
                    throw CollectionError.printRequired
                }
                guard print.offers(source.finish) else { throw CollectionError.finishNotOffered(source.finish) }
            }
            return (CopyFields(source), false)
        }
    }

    /// The finish a choice gives on `print` (Decision 14).
    static func finish(_ choice: FinishChoice, of print: EffectivePrint) throws -> (Finish, fellBack: Bool) {
        switch choice {
        case .printDefault:
            return (print.defaultFinish, false)
        case let .exactly(finish):
            guard finish != .unknown else { throw CollectionError.unknownFinishNotAllowed }
            guard print.offers(finish) else { throw CollectionError.finishNotOffered(finish) }
            return (finish, false)
        case let .preferred(finish):
            guard finish != .unknown else { throw CollectionError.unknownFinishNotAllowed }
            return print.offers(finish) ? (finish, false) : (print.defaultFinish, true)
        }
    }
}
