// Groups copies by the web's eight fields, compared exactly (design, Decision 11, and
// `collection-management` "Per-Copy Persistence And Exact Grouping" and "Deterministic
// Representative Copy And Group Resizing"), and values each group.
import Foundation
import GrimoireData

/// `manual`: a game other than `mtg`. `catalogUnavailable` applies to every group when the catalog failed to open.
public enum GroupPrintState: Sendable, Equatable { case inCatalog, notInCatalog, noPrint, manual, catalogUnavailable }

public struct CollectionGroup: Sendable, Equatable, Identifiable {
    public var id: UUID { representativeID }
    public let representativeID: UUID, copies: [Copy]            // insertion order, then id
    public let game: String, name: String, setCode: String?, collectorNumber: String?
    public let catalogPrintID: UUID?, finish: Finish, condition: Condition, notes: String?
    public let print: EffectivePrint?, valuation: Valuation, newestInsertedAt: Date
    let catalogAvailable: Bool

    public var copyCount: Int { copies.count }

    public var printState: GroupPrintState {
        if !catalogAvailable { return .catalogUnavailable }
        if game != "mtg" { return .manual }
        guard catalogPrintID != nil else { return .noPrint }
        return print == nil ? .notInCatalog : .inCatalog
    }
}

extension CollectionGroup {
    /// This group answered under `id`, one of its copies: a create answers under its lowest
    /// added id, and an update or a single-group read under the addressed copy (`collection-management`
    /// "Deterministic Representative Copy And Group Resizing"). A list keeps the lowest id.
    func addressed(by id: UUID) -> CollectionGroup {
        CollectionGroup(
            representativeID: id, copies: copies, game: game, name: name, setCode: setCode,
            collectorNumber: collectorNumber, catalogPrintID: catalogPrintID, finish: finish, condition: condition,
            notes: notes, print: print, valuation: valuation, newestInsertedAt: newestInsertedAt,
            catalogAvailable: catalogAvailable)
    }
}

enum Grouping {
    /// The groups of `copies`, in representative id order. `prints` holds the effective prints
    /// the catalog has, by id; a copy whose print id is not among them has no print.
    static func groups(copies: [Copy], prints: [UUID: EffectivePrint], catalogAvailable: Bool) -> [CollectionGroup] {
        var members: [GroupKey: [OrderedCopy]] = [:]
        for copy in copies {
            members[GroupKey(copy), default: []].append(OrderedCopy(copy))
        }
        var groups: [(idText: String, group: CollectionGroup)] = []
        groups.reserveCapacity(members.count)
        for ordered in members.values {
            let sorted = ordered.sorted { $0.precedes($1) }
            let representative = ordered.min { $0.idText < $1.idText }!
            let first = sorted[0].copy
            let print = first.catalogPrintID.flatMap { prints[$0] }
            let group = CollectionGroup(
                representativeID: representative.copy.id, copies: sorted.map(\.copy),
                game: first.game, name: first.name, setCode: first.setCode, collectorNumber: first.collectorNumber,
                catalogPrintID: first.catalogPrintID, finish: first.finish, condition: first.condition, notes: first.notes,
                print: print,
                valuation: Valuation.value(copyCount: sorted.count, finish: first.finish, condition: first.condition, print: print),
                newestInsertedAt: sorted[sorted.count - 1].copy.insertedAt,
                catalogAvailable: catalogAvailable)
            groups.append((representative.idText, group))
        }
        return groups.sorted { $0.idText < $1.idText }.map(\.group)
    }
}

/// A copy with its id's lower-case text, which orders ids as the web's `id::text` does.
private struct OrderedCopy {
    let copy: Copy
    let idText: String

    init(_ copy: Copy) {
        self.copy = copy
        idText = copy.id.uuidString.lowercased()
    }

    /// Insertion time, then id text. The id text is ASCII, so String order is byte order.
    func precedes(_ other: OrderedCopy) -> Bool {
        copy.insertedAt != other.copy.insertedAt ? copy.insertedAt < other.copy.insertedAt : idText < other.idText
    }
}

/// The eight grouping fields. Text is compared by its UTF-8 bytes, never by Swift's canonical
/// equivalence, so a precomposed and a decomposed letter differ, as they do in the stored rows.
private struct GroupKey: Hashable {
    let game: ExactText, name: ExactText, setCode: ExactText?, collectorNumber: ExactText?
    let catalogPrintID: UUID?, finish: Finish, condition: Condition, notes: ExactText?

    init(_ copy: Copy) {
        game = ExactText(copy.game)
        name = ExactText(copy.name)
        setCode = copy.setCode.map(ExactText.init)
        collectorNumber = copy.collectorNumber.map(ExactText.init)
        catalogPrintID = copy.catalogPrintID
        finish = copy.finish
        condition = copy.condition
        notes = copy.notes.map(ExactText.init)
    }
}

/// A string that is equal to another only when their UTF-8 bytes are.
struct ExactText: Hashable {
    let text: String

    init(_ text: String) { self.text = text }

    static func == (left: ExactText, right: ExactText) -> Bool {
        left.text.utf8.elementsEqual(right.text.utf8)
    }

    func hash(into hasher: inout Hasher) {
        var text = text
        text.withUTF8 { hasher.combine(bytes: UnsafeRawBufferPointer($0)) }
    }
}
