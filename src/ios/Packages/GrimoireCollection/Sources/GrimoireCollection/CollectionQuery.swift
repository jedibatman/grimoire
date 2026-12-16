// What the Collection screen asks for and what it gets back (design, Decisions 11 and 12, and
// Global Constraints, Limits): search, filters, and sort over the groups, with totals that
// always describe the whole collection.
import Foundation
import GrimoireData

public enum PriceFilter: Sendable { case all, priced, noPrice }

public struct CollectionQuery: Sendable, Equatable {
    /// The longest search, in code points, after trimming.
    static let maxTextLength = 200

    public var text: String
    public var sort: CollectionSort
    public var finishes: Set<Finish>             // empty: every finish
    public var conditions: Set<Condition>        // empty: every condition
    public var price: PriceFilter

    public init(
        text: String = "", sort: CollectionSort = .name, finishes: Set<Finish> = [], conditions: Set<Condition> = [],
        price: PriceFilter = .all
    ) {
        self.text = text
        self.sort = sort
        self.finishes = finishes
        self.conditions = conditions
        self.price = price
    }

    /// The search as lower-cased UTF-8: the text trimmed of Unicode white space, cut to 200
    /// code points, and lower-cased by `TextCase.lowerSimple`, the web's `ToLowerInvariant`
    /// (clarified 12/16/2026 by the orchestrator); nil when nothing is left.
    var searchNeedle: [UInt8]? {
        let scalars = text.unicodeScalars
        guard let first = scalars.firstIndex(where: { !$0.properties.isWhitespace }),
              let last = scalars.lastIndex(where: { !$0.properties.isWhitespace })
        else { return nil }
        var view = String.UnicodeScalarView()
        view.append(contentsOf: scalars[first...last].prefix(Self.maxTextLength))
        return Array(TextCase.lowerSimple(String(view)).utf8)
    }

    /// Whether `group` passes the finish, condition, and price filters.
    func filters(_ group: CollectionGroup) -> Bool {
        guard finishes.isEmpty || finishes.contains(group.finish),
              conditions.isEmpty || conditions.contains(group.condition)
        else { return false }
        switch price {
        case .all: return true
        case .priced: return group.valuation.status == .priced
        case .noPrice: return group.valuation.status != .priced
        }
    }

    /// Whether the group's name, set code, or notes, lower-cased as the needle is, contain `needle`.
    static func matches(_ group: CollectionGroup, needle: [UInt8]) -> Bool {
        [group.name, group.setCode, group.notes].contains { field in
            field.map { contains(Array(TextCase.lowerSimple($0).utf8), needle) } ?? false
        }
    }

    /// Whether `needle` occurs in `haystack`, byte for byte. UTF-8 is self-synchronizing, so a
    /// byte match is a match of whole scalars.
    private static func contains(_ haystack: [UInt8], _ needle: [UInt8]) -> Bool {
        guard needle.count <= haystack.count else { return false }
        if needle.isEmpty { return true }
        for start in 0...(haystack.count - needle.count)
        where haystack[start] == needle[0] && haystack[start..<(start + needle.count)].elementsEqual(needle) {
            return true
        }
        return false
    }
}

public struct CollectionTotals: Sendable, Equatable {
    public let copies: Int, groups: Int, priced: Int, missingFinish: Int, missingPrice: Int
    public let valueUSD: Decimal, oldestPriceDate: Date?

    /// The web's aggregates: copies, groups, groups by status, and the sum of priced
    /// estimates from zero; and the oldest `pricesAsOf` among priced groups.
    init(_ groups: [CollectionGroup]) {
        var copies = 0, priced = 0, missingFinish = 0, missingPrice = 0
        var value = Decimal(0)
        var oldest: Date?
        for group in groups {
            copies += group.copyCount
            switch group.valuation.status {
            case .priced:
                priced += 1
                value += group.valuation.estimatedValueUSD ?? 0
                if let date = group.print?.pricesAsOf, oldest.map({ date < $0 }) ?? true { oldest = date }
            case .missingFinish: missingFinish += 1
            case .missingPrice: missingPrice += 1
            }
        }
        self.init(
            copies: copies, groups: groups.count, priced: priced, missingFinish: missingFinish, missingPrice: missingPrice,
            valueUSD: value, oldestPriceDate: oldest)
    }

    init(copies: Int, groups: Int, priced: Int, missingFinish: Int, missingPrice: Int, valueUSD: Decimal, oldestPriceDate: Date?) {
        self.copies = copies
        self.groups = groups
        self.priced = priced
        self.missingFinish = missingFinish
        self.missingPrice = missingPrice
        self.valueUSD = valueUSD
        self.oldestPriceDate = oldestPriceDate
    }
}

public struct CollectionSnapshot: Sendable, Equatable {
    public let groups: [CollectionGroup]       // after query
    public let totals: CollectionTotals        // whole collection
    public let matchingGroupCount: Int         // groups passing the search and filters
}
