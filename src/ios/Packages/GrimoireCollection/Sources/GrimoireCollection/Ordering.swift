// The collection's orders (design, Decision 11): the web's Name order (its identity key) and
// Highest Value order from CollectionOrderingProductRule, and the phone's Recently Added.
// Text is compared by UTF-8 bytes, and names and notes are lower-cased by TextCase.lower, the
// web's TextCaseMapping.Downcase.
import Foundation
import GrimoireData

public enum CollectionSort: String, Sendable { case name, value, recent }

enum Ordering {
    /// `groups` in `sort` order. Groups that tie on every ordered field (they differ only in
    /// game or print id) come in representative id order, so the order never depends on the input's.
    static func sorted(_ groups: [CollectionGroup], by sort: CollectionSort) -> [CollectionGroup] {
        let keyed = groups.map { (group: $0, key: NameKey($0)) }
        let ordered = keyed.sorted { left, right in
            let compared: Int = switch sort {
            case .name: 0
            case .value: compareValueDescending(left.group.valuation.estimatedValueUSD, right.group.valuation.estimatedValueUSD)
            case .recent: compareDescending(left.group.newestInsertedAt, right.group.newestInsertedAt)
            }
            return (compared != 0 ? compared : left.key.compare(right.key)) < 0
        }
        return ordered.map(\.group)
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

/// The web's identity key, as UTF-8 bytes: the name lower-cased, the set code and collector
/// number with nil as empty, the finish and condition tokens, then notes, present (lower-cased)
/// before absent; and the representative id's text, which breaks a full tie.
private struct NameKey {
    let name: [UInt8], setCode: [UInt8], collectorNumber: [UInt8], finish: [UInt8], condition: [UInt8]
    let notes: [UInt8]?
    let id: [UInt8]

    init(_ group: CollectionGroup) {
        name = Array(TextCase.lower(group.name).utf8)
        setCode = Array((group.setCode ?? "").utf8)
        collectorNumber = Array((group.collectorNumber ?? "").utf8)
        finish = Array(group.finish.rawValue.utf8)
        condition = Array(group.condition.rawValue.utf8)
        notes = group.notes.map { Array(TextCase.lower($0).utf8) }
        id = Array(group.representativeID.uuidString.lowercased().utf8)
    }

    func compare(_ other: NameKey) -> Int {
        var compared = Self.compareBytes(name, other.name)
        if compared == 0 { compared = Self.compareBytes(setCode, other.setCode) }
        if compared == 0 { compared = Self.compareBytes(collectorNumber, other.collectorNumber) }
        if compared == 0 { compared = Self.compareBytes(finish, other.finish) }
        if compared == 0 { compared = Self.compareBytes(condition, other.condition) }
        if compared != 0 { return compared }
        switch (notes, other.notes) {
        case let (left?, right?):
            let compared = Self.compareBytes(left, right)
            if compared != 0 { return compared }
        case (.some, nil): return -1
        case (nil, .some): return 1
        case (nil, nil): break
        }
        return Self.compareBytes(id, other.id)
    }

    /// Byte order, a shorter prefix first.
    private static func compareBytes(_ left: [UInt8], _ right: [UInt8]) -> Int {
        for (a, b) in zip(left, right) where a != b {
            return a < b ? -1 : 1
        }
        return left.count == right.count ? 0 : (left.count < right.count ? -1 : 1)
    }
}
