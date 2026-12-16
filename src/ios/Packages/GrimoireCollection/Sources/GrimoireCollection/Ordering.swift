// The collection's orders (design, Decision 11): the web's Name order (its grouped list's SQL
// order), its Highest Value order from CollectionOrderingProductRule, whose ties use that
// rule's identity key, and the phone's Recently Added, whose ties use the Name order. Text is
// compared by UTF-8 bytes; names (and, in the identity key, notes) are lower-cased by
// TextCase.lower, the web's TextCaseMapping.Downcase.
import Foundation
import GrimoireData

public enum CollectionSort: String, Sendable { case name, value, recent }

enum Ordering {
    /// `groups` in `sort` order. Groups that tie on every ordered field (they differ only in
    /// game or print id) come in representative id order, so the order never depends on the input's.
    static func sorted(_ groups: [CollectionGroup], by sort: CollectionSort) -> [CollectionGroup] {
        switch sort {
        case .name:
            return sorted(groups, key: NameKey.init) { _, _ in 0 }
        case .value:
            return sorted(groups, key: IdentityKey.init) {
                compareValueDescending($0.valuation.estimatedValueUSD, $1.valuation.estimatedValueUSD)
            }
        case .recent:
            return sorted(groups, key: NameKey.init) { compareDescending($0.newestInsertedAt, $1.newestInsertedAt) }
        }
    }

    /// `groups` by `first`, then by `key`, each key built once.
    private static func sorted<Key: GroupKey>(
        _ groups: [CollectionGroup], key: (CollectionGroup) -> Key, first: (CollectionGroup, CollectionGroup) -> Int
    ) -> [CollectionGroup] {
        groups.map { (group: $0, key: key($0)) }
            .sorted { left, right in
                let compared = first(left.group, right.group)
                return (compared != 0 ? compared : left.key.compare(right.key)) < 0
            }
            .map(\.group)
    }

    /// Priced estimates descending by decimal value (so 1.0 and 1.00 tie), unpriced last.
    private static func compareValueDescending(_ left: Decimal?, _ right: Decimal?) -> Int {
        switch (left, right) {
        case (nil, nil): 0
        case (nil, _): 1
        case (_, nil): -1
        case let (left?, right?): left == right ? 0 : (left > right ? -1 : 1)
        }
    }

    private static func compareDescending(_ left: Date, _ right: Date) -> Int {
        left == right ? 0 : (left > right ? -1 : 1)
    }
}

private protocol GroupKey {
    func compare(_ other: Self) -> Int
}

/// Byte order, a shorter prefix first.
private func compareBytes(_ left: [UInt8], _ right: [UInt8]) -> Int {
    for (a, b) in zip(left, right) where a != b {
        return a < b ? -1 : 1
    }
    return left.count == right.count ? 0 : (left.count < right.count ? -1 : 1)
}

/// Byte order with nil last, as PostgreSQL's ascending default puts nulls.
private func compareNilLast(_ left: [UInt8]?, _ right: [UInt8]?) -> Int {
    switch (left, right) {
    case let (left?, right?): compareBytes(left, right)
    case (.some, nil): -1
    case (nil, .some): 1
    case (nil, nil): 0
    }
}

/// The web's grouped list order (CollectionSql's `ORDER BY lower(c.name), c.set_code,
/// c.collector_number, c.finish, c.condition, c.notes NULLS LAST`), as UTF-8 bytes: the name
/// lower-cased, then the set code, collector number, finish and condition tokens, and notes,
/// each as stored with nil last; and the representative id's text, which breaks a full tie
/// (clarified 12/16/2026 by the orchestrator).
private struct NameKey: GroupKey {
    let name: [UInt8], setCode: [UInt8]?, collectorNumber: [UInt8]?, finish: [UInt8], condition: [UInt8]
    let notes: [UInt8]?
    let id: [UInt8]

    init(_ group: CollectionGroup) {
        name = Array(TextCase.lower(group.name).utf8)
        setCode = group.setCode.map { Array($0.utf8) }
        collectorNumber = group.collectorNumber.map { Array($0.utf8) }
        finish = Array(group.finish.rawValue.utf8)
        condition = Array(group.condition.rawValue.utf8)
        notes = group.notes.map { Array($0.utf8) }
        id = Array(group.representativeID.uuidString.lowercased().utf8)
    }

    func compare(_ other: NameKey) -> Int {
        var compared = compareBytes(name, other.name)
        if compared == 0 { compared = compareNilLast(setCode, other.setCode) }
        if compared == 0 { compared = compareNilLast(collectorNumber, other.collectorNumber) }
        if compared == 0 { compared = compareBytes(finish, other.finish) }
        if compared == 0 { compared = compareBytes(condition, other.condition) }
        if compared == 0 { compared = compareNilLast(notes, other.notes) }
        return compared != 0 ? compared : compareBytes(id, other.id)
    }
}

/// The web's identity key (CollectionOrderingProductRule.CompareIdentity), which orders
/// Highest Value ties, as UTF-8 bytes: the name lower-cased, the set code and collector number
/// with nil as empty, the finish and condition tokens, then notes, present (lower-cased) before
/// absent. The web sorts its Name-ordered list stably, so a full tie falls to the Name order.
private struct IdentityKey: GroupKey {
    let name: [UInt8], setCode: [UInt8], collectorNumber: [UInt8], finish: [UInt8], condition: [UInt8]
    let notes: [UInt8]?
    let nameOrder: NameKey

    init(_ group: CollectionGroup) {
        name = Array(TextCase.lower(group.name).utf8)
        setCode = Array((group.setCode ?? "").utf8)
        collectorNumber = Array((group.collectorNumber ?? "").utf8)
        finish = Array(group.finish.rawValue.utf8)
        condition = Array(group.condition.rawValue.utf8)
        notes = group.notes.map { Array(TextCase.lower($0).utf8) }
        nameOrder = NameKey(group)
    }

    func compare(_ other: IdentityKey) -> Int {
        var compared = compareBytes(name, other.name)
        if compared == 0 { compared = compareBytes(setCode, other.setCode) }
        if compared == 0 { compared = compareBytes(collectorNumber, other.collectorNumber) }
        if compared == 0 { compared = compareBytes(finish, other.finish) }
        if compared == 0 { compared = compareBytes(condition, other.condition) }
        if compared == 0 { compared = compareNilLast(notes, other.notes) }
        return compared != 0 ? compared : nameOrder.compare(other.nameOrder)
    }
}
