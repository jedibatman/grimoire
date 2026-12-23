// Maps a ManaBox record's own values to a copy's, as the web's ManaBoxFieldMapping does: every
// value trimmed, tokens ignoring case.
import Foundation
import GrimoireData

/// A record before the catalog is read. A value that did not map is nil.
struct ManaBoxMappedRow {
    let line: Int
    let name: String, setCode: String, collectorNumber: String   // as written
    let scryfallID: String                                       // trimmed
    var error: ManaBoxRowError?
    var copies: Int?, finish: Finish?, condition: Condition?
    var warnings: [ManaBoxIssue] = []                            // none on a row with an error
}

enum ManaBoxMapping {
    private static let finishes: [(String, Finish)] = [("", .nonfoil), ("normal", .nonfoil), ("foil", .foil), ("etched", .etched)]

    /// Cardmarket's grades are stricter than the US grades of the same names, so most land lower.
    private static let conditions: [(String, Condition)] = [
        ("", .nearMint), ("mint", .mint), ("near_mint", .nearMint), ("excellent", .lightPlayed), ("good", .moderatelyPlayed),
        ("light_played", .heavilyPlayed), ("played", .damaged), ("poor", .damaged),
    ]

    static func map(_ record: CSVRecord, _ header: ManaBoxHeader) -> ManaBoxMappedRow {
        func value(_ column: ManaBoxColumn) -> String { PortabilityText.trimmed(header.field(column, of: record)) }
        func token<Token>(_ column: ManaBoxColumn, _ tokens: [(String, Token)]) -> Token? {
            let value = value(column)
            return tokens.first { PortabilityText.equalsIgnoringCase($0.0, value) }?.1
        }

        var row = ManaBoxMappedRow(
            line: record.line, name: header.field(.name, of: record), setCode: header.field(.setCode, of: record),
            collectorNumber: header.field(.collectorNumber, of: record), scryfallID: value(.scryfallID))
        guard record.fields.count == header.fieldCount else {
            row.error = .malformedRow
            return row
        }

        row.copies = quantity(value(.quantity))
        row.finish = token(.foil, finishes)
        row.condition = token(.condition, conditions)
        row.error = row.copies == nil ? .invalidQuantity
            : row.finish == nil ? .invalidFinish
            : row.condition == nil ? .invalidCondition
            : nil
        guard row.error == nil else { return row }

        let language = value(.language)
        if !language.isEmpty, !PortabilityText.equalsIgnoringCase(language, "en") {
            row.warnings.append(ManaBoxIssue(.languageNotRecorded, line: row.line, details: ["language": language]))
        }
        let flagged = ManaBoxColumn.flags.filter { PortabilityText.equalsIgnoringCase(value($0), "true") }
        if !flagged.isEmpty {
            row.warnings.append(ManaBoxIssue(
                .attributeNotRecorded, line: row.line, details: ["attributes": flagged.map(\.rawValue).joined(separator: ", ")]))
        }
        return row
    }

    /// ASCII digits only, from 1 to 5,000, leading zeros allowed.
    private static func quantity(_ text: String) -> Int? {
        var quantity = 0
        for byte in text.utf8 {
            guard (UInt8(ascii: "0")...UInt8(ascii: "9")).contains(byte) else { return nil }
            quantity = quantity * 10 + Int(byte - UInt8(ascii: "0"))
            if quantity > ManaBoxLimits.maxQuantity { return nil }
        }
        return quantity > 0 ? quantity : nil
    }
}
