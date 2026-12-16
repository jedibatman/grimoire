// The web's casing on the phone (change add-ios-catalog-and-collection, Decision 22): each
// scalar is replaced by its mapping in the tables generated from src/contracts/text/case-v1.json,
// which the web's TextCaseMapping writes in production's invariant globalization mode. No
// context or locale rule applies (no final sigma), and the system's Unicode case data is
// never read, so the result does not change with the phone's iOS version.

public enum TextCase {
    /// `TextCaseMapping.Downcase`: each scalar's full lower case (`İ` becomes `i̇`).
    public static func lower(_ text: String) -> String { TextCaseTable.lower.map(text, full: true) }

    /// `Rune.ToLowerInvariant` per scalar (`İ` stays `İ`).
    public static func lowerSimple(_ text: String) -> String { TextCaseTable.lower.map(text, full: false) }

    /// `TextCaseMapping.Upcase`: each scalar's full upper case (`ß` becomes `SS`, `ı` becomes `I`).
    public static func upper(_ text: String) -> String { TextCaseTable.upper.map(text, full: true) }

    /// `Rune.ToUpperInvariant` per scalar (`ß` and `ı` stay).
    public static func upperSimple(_ text: String) -> String { TextCaseTable.upper.map(text, full: false) }
}

/// One generated table: the scalars it maps, ascending, with their simple mappings, and the
/// scalars whose full mapping is not their simple one, with that mapping's scalars.
struct TextCaseTable: Sendable {
    let scalars: [UInt32]
    let simple: [UInt32]
    let expansionScalars: [UInt32]
    let expansionStarts: [Int]           // each expansion's first index in expansionValues, then the end
    let expansionValues: [UInt32]

    static let lower = TextCaseTable(
        scalars: TextCaseTables.lowerScalars, simple: TextCaseTables.lowerSimple,
        expansionScalars: TextCaseTables.lowerExpansionScalars, expansionStarts: TextCaseTables.lowerExpansionStarts,
        expansionValues: TextCaseTables.lowerExpansionValues)

    static let upper = TextCaseTable(
        scalars: TextCaseTables.upperScalars, simple: TextCaseTables.upperSimple,
        expansionScalars: TextCaseTables.upperExpansionScalars, expansionStarts: TextCaseTables.upperExpansionStarts,
        expansionValues: TextCaseTables.upperExpansionValues)

    /// `text` with each scalar the table holds replaced by its full or simple mapping; any
    /// other scalar is kept.
    func map(_ text: String, full: Bool) -> String {
        var result = String.UnicodeScalarView()
        for scalar in text.unicodeScalars {
            guard let index = Self.index(of: scalar.value, in: scalars) else {
                result.append(scalar)
                continue
            }
            if full, let expansion = Self.index(of: scalar.value, in: expansionScalars) {
                for position in expansionStarts[expansion]..<expansionStarts[expansion + 1] {
                    result.append(Self.scalar(expansionValues[position]))
                }
            } else {
                result.append(Self.scalar(simple[index]))
            }
        }
        return String(result)
    }

    /// The index of `value` in the ascending `values`, by binary search.
    private static func index(of value: UInt32, in values: [UInt32]) -> Int? {
        var low = 0
        var high = values.count
        while low < high {
            let middle = (low + high) / 2
            if values[middle] < value {
                low = middle + 1
            } else {
                high = middle
            }
        }
        return low < values.count && values[low] == value ? low : nil
    }

    /// The generator writes only Unicode scalar values (scripts/ios/text-tables.mjs refuses others).
    private static func scalar(_ value: UInt32) -> Unicode.Scalar {
        Unicode.Scalar(value)!
    }
}
