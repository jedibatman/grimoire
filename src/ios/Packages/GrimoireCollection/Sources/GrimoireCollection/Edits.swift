// Group and copy edits (design, Decision 13, and the spec's "Phone Collection Changes"): the
// web's partial group mutation and resize, plus the phone's per-copy edit, each in one
// transaction that re-reads the addressed copy and its group and writes nothing when refused.
// A change that names the copies it was shown for is refused when they are others by then.
import Foundation
import GRDB
import GrimoireData

extension CollectionService {
    /// Applies `changes` to every copy of the addressed copy's group, resizing it to
    /// `changes.copies` (the addressed copy and the oldest others are kept). Answers the
    /// resulting group under the addressed copy.
    public func updateGroup(
        addressedCopyID: UUID, _ changes: GroupChanges, expecting shown: ShownCopies? = nil
    ) async throws -> CollectionGroup {
        try await edit(
            addressedCopyID,
            Edit(printID: changes.printID, finish: changes.finish, condition: changes.condition, notes: changes.notes),
            copies: changes.copies, wholeGroup: true, expecting: shown)
    }

    /// Applies `changes` to one copy alone, so it leaves its group. Answers its resulting group under it.
    public func updateCopy(
        copyID: UUID, _ changes: CopyChanges, expecting shown: ShownCopies? = nil
    ) async throws -> CollectionGroup {
        try await edit(
            copyID,
            Edit(printID: changes.printID, finish: changes.finish, condition: changes.condition, notes: changes.notes),
            copies: nil, wholeGroup: false, expecting: shown)
    }

    /// Deletes every copy of the addressed copy's group and answers how many there were.
    public func deleteGroup(addressedCopyID: UUID, expecting shown: ShownCopies? = nil) async throws -> Int {
        try await user.writer.write { db in
            guard let copy = try CopyRows.copy(db, id: addressedCopyID) else { throw CollectionError.notFound }
            let rows = try CopyRows.group(db, of: CopyFields(copy))
            try shown?.check(rows)
            try CopyRows.delete(db, ids: rows.map(\.id))
            return rows.count
        }
    }

    /// Deletes one copy.
    public func deleteCopy(copyID: UUID) async throws {
        try await user.writer.write { db in
            try db.execute(sql: "DELETE FROM copies WHERE id = ?", arguments: [CopyRows.text(copyID)])
            if db.changesCount == 0 { throw CollectionError.notFound }
        }
    }

    /// The group holding `copyID`, answered under it, or nil when no copy has that id.
    public func group(containing copyID: UUID) async throws -> CollectionGroup? {
        let printID = try await user.writer.read { db in try CopyRows.copy(db, id: copyID)?.catalogPrintID }
        return try await withResolvedPrints(Set([printID].compactMap { $0 })) { db, prints in
            guard let copy = try CopyRows.copy(db, id: copyID) else { return nil }
            return try self.answer(db, CopyFields(copy), prints: prints, addressedBy: copyID)
        }
    }

    private func edit(
        _ addressedID: UUID, _ edit: Edit, copies: Int?, wholeGroup: Bool, expecting shown: ShownCopies?
    ) async throws -> CollectionGroup {
        if let copies, !CollectionLimits.copiesPerChange.contains(copies) { throw CollectionError.invalidCount }
        let current = try await user.writer.read { db in try CopyRows.copy(db, id: addressedID) }
        guard let current else { throw CollectionError.notFound }
        let needed = Set([current.catalogPrintID, edit.printID].compactMap { $0 })
        return try await withResolvedPrints(needed) { db, prints in
            guard let copy = try CopyRows.copy(db, id: addressedID) else { throw CollectionError.notFound }
            let rows = wholeGroup ? try CopyRows.group(db, of: CopyFields(copy)) : [copy]
            try shown?.check(rows)
            let fields = try edit.result(
                for: CopyFields(copy), prints: prints, catalogAvailable: self.catalog.isCatalogAvailable)
            try fields.checkLengths()

            let plan = Resize.plan(rows, addressedID: addressedID, keeping: copies ?? rows.count)
            let now = Timestamp.wholeSeconds(self.now())
            try Timestamps.rewriteCopies(db, ids: plan.keep, with: fields, now: now)
            try CopyRows.delete(db, ids: plan.drop)
            try CopyRows.insert(db, ids: (0..<plan.added).map { _ in self.newID() }, fields: fields, at: now)
            return try self.answer(db, fields, prints: prints, addressedBy: addressedID)
        }
    }
}

extension ShownCopies {
    /// Throws `groupChanged` unless `rows`, the copies about to change, are exactly these, with
    /// this print. The copies of a group share one print id.
    fileprivate func check(_ rows: [Copy]) throws {
        guard Set(rows.map(\.id)) == copyIDs, rows.allSatisfy({ $0.catalogPrintID == catalogPrintID }) else {
            throw CollectionError.groupChanged
        }
    }
}

/// The edited fields of a group or a copy; a nil field is left as it is.
struct Edit: Sendable {
    var printID: UUID?, finish: Finish?, condition: Condition?, notes: String??

    /// The resulting eight fields of a copy now holding `current`, by its print state
    /// (Decision 13). Throws `CollectionError` when the edit is refused. No result clears a
    /// print id: a print is only ever replaced by another valid one.
    func result(for current: CopyFields, prints: ResolvedPrints, catalogAvailable: Bool) throws -> CopyFields {
        // A value equal to the stored one is no change, as on the web.
        let newPrintID = printID.flatMap { $0 == current.catalogPrintID ? nil : $0 }
        let newFinish = finish.flatMap { $0 == current.finish ? nil : $0 }
        if newFinish == .unknown { throw CollectionError.unknownFinishNotAllowed }

        var result = current
        if let condition { result.condition = condition }
        if let notes { result.notes = CopyFields.normalizedNotes(notes) }

        guard catalogAvailable else {
            // No print can be chosen or checked: every group keeps its print id (or its absence) and finish.
            if newPrintID != nil { throw CollectionError.catalogUnavailable }
            if newFinish != nil { throw CollectionError.printRequired }
            return result
        }

        let print: EffectivePrint?
        if let newPrintID {
            guard let chosen = try prints.print(newPrintID) else { throw CollectionError.printNotFound }
            print = chosen
        } else if current.game == "mtg", let printID = current.catalogPrintID {
            print = try prints.print(printID)
        } else {
            print = nil
        }

        guard let print else {
            if current.game == "mtg" {
                // No print: the web requires a valid one. Not in this catalog: no finish list
                // can be checked, so only a new valid print may come with a finish change.
                if current.catalogPrintID == nil || newFinish != nil { throw CollectionError.printRequired }
            } else if let newFinish {
                result.finish = newFinish
            }
            return result
        }

        result.takeIdentity(of: print)
        if let newFinish {
            guard print.offers(newFinish) else { throw CollectionError.finishNotOffered(newFinish) }
            result.finish = newFinish
        } else if current.finish == .unknown {
            // `unknown` is kept on an edit that does not change the finish, a new print included.
        } else if newPrintID != nil {
            result.finish = print.offers(current.finish) ? current.finish : print.defaultFinish
        } else if !print.offers(current.finish) {
            throw CollectionError.finishNotOffered(current.finish)
        }
        return result
    }
}

/// The web's resize (`CollectionResizingProductRule.Plan`).
enum Resize {
    struct Plan: Equatable { let keep: [UUID], drop: [UUID], added: Int }

    /// Orders `copies` by insertion time, then id text; keeps the addressed copy plus the
    /// oldest others up to `count` (at least 1), drops the rest, and adds copies for an increase.
    static func plan(_ copies: [Copy], addressedID: UUID, keeping count: Int) -> Plan {
        let ordered = copies.sorted {
            $0.insertedAt != $1.insertedAt
                ? $0.insertedAt < $1.insertedAt : CopyRows.text($0.id) < CopyRows.text($1.id)
        }
        let target = max(count, 1)
        let keep: [UUID]
        if !ordered.contains(where: { $0.id == addressedID }) {
            keep = ordered.prefix(target).map(\.id)
        } else {
            let others = ordered.lazy.filter { $0.id != addressedID }.prefix(target - 1).map(\.id)
            keep = [addressedID] + others
        }
        let kept = Set(keep)
        return Plan(
            keep: keep, drop: ordered.map(\.id).filter { !kept.contains($0) }, added: max(target - ordered.count, 0))
    }
}
