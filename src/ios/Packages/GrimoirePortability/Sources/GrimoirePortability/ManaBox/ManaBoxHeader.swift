// Finds a ManaBox export's columns as the web's ManaBoxHeader does: by name, trimmed and
// ignoring case, never by position.

/// The columns the import reads, required ones first; it ignores any other.
enum ManaBoxColumn: String, CaseIterable {
    case name = "Name", setCode = "Set code", collectorNumber = "Collector number", quantity = "Quantity", foil = "Foil",
         scryfallID = "Scryfall ID"
    case condition = "Condition", language = "Language", misprint = "Misprint", altered = "Altered", signed = "Signed", proxy = "Proxy"

    static let required: [ManaBoxColumn] = [.name, .setCode, .collectorNumber, .quantity, .foil, .scryfallID]
    /// Those whose `true` the import warns about.
    static let flags: [ManaBoxColumn] = [.misprint, .altered, .signed, .proxy]
}

struct ManaBoxHeader {
    enum Recognition {
        case supported(ManaBoxHeader)
        case unsupported(missing: [ManaBoxColumn], duplicated: [ManaBoxColumn])
    }

    let fieldCount: Int
    private let positions: [ManaBoxColumn: Int]

    /// A required column that is missing or repeated makes the header unsupported; of a repeated
    /// optional column the first is read.
    static func recognize(_ fields: [String]) -> Recognition {
        var positions: [ManaBoxColumn: Int] = [:]
        var repeated: Set<ManaBoxColumn> = []
        for (index, field) in fields.enumerated() {
            let name = PortabilityText.trimmed(field)
            // The compare is scalar by scalar, and the column names are ASCII.
            let length = PortabilityText.codePointCount(name)
            for column in ManaBoxColumn.allCases
            where column.rawValue.utf8.count == length && PortabilityText.equalsIgnoringCase(name, column.rawValue) {
                if positions[column] == nil { positions[column] = index } else { repeated.insert(column) }
            }
        }
        let missing = ManaBoxColumn.required.filter { positions[$0] == nil }
        let duplicated = ManaBoxColumn.required.filter(repeated.contains)
        guard missing.isEmpty, duplicated.isEmpty else { return .unsupported(missing: missing, duplicated: duplicated) }
        return .supported(ManaBoxHeader(fieldCount: fields.count, positions: positions))
    }

    /// The record's field in that column, as written; empty when the header or the record has none.
    func field(_ column: ManaBoxColumn, of record: CSVRecord) -> String {
        guard let index = positions[column], index < record.fields.count else { return "" }
        return record.fields[index]
    }
}
