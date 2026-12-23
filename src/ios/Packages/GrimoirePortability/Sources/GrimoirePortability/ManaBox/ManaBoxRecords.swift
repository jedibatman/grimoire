// What a ManaBox CSV import reports: the web's codes, in its order, and its rows (design,
// Interfaces).
import Foundation
import GrimoireData

public enum ManaBoxLimits {
    public static let maxFileBytes = 2_097_152
    public static let maxRows = 10_000
    public static let maxCopies = 25_000
    public static let maxQuantity = 5_000
}

/// A problem with the whole file; the first one, in this order, is reported.
public enum ManaBoxFileIssue: String, Sendable, CaseIterable {
    case fileTooLarge = "file_too_large"
    case invalidEncoding = "invalid_encoding"
    case malformedCSV = "malformed_csv"
    case unsupportedCSVHeader = "unsupported_csv_header"
    case tooManyRows = "too_many_rows"
    case emptyImport = "empty_import"
    case importTooLarge = "import_too_large"
    case noImportableRows = "no_importable_rows"
}

/// Why a row is skipped; the first one, in this order, is reported.
public enum ManaBoxRowError: String, Sendable, CaseIterable {
    case malformedRow = "malformed_row"
    case invalidQuantity = "invalid_quantity"
    case invalidFinish = "invalid_finish"
    case invalidCondition = "invalid_condition"
    case printNotFound = "print_not_found"
    case ambiguousPrint = "ambiguous_print"
    case printNameMismatch = "print_name_mismatch"
    case finishUnavailable = "finish_unavailable"
}

public enum ManaBoxRowWarning: String, Sendable, CaseIterable {
    case scryfallIDNotInCatalog = "scryfall_id_not_in_catalog"
    case languageNotRecorded = "language_not_recorded"
    case attributeNotRecorded = "attribute_not_recorded"
}

public struct ManaBoxIssue: Sendable, Equatable {
    public enum Severity: String, Sendable { case error, warning }
    public let severity: Severity, code: String
    public let line: Int?   // nil for a problem with the whole file
    public let message: String, details: [String: String]

    private init(_ severity: Severity, _ code: String, _ line: Int?, _ message: String, _ details: [String: String]) {
        self.severity = severity
        self.code = code
        self.line = line
        self.message = message
        self.details = details
    }

    init(_ issue: ManaBoxFileIssue, details: [String: String] = [:]) {
        self.init(.error, issue.rawValue, nil, issue.message, details)
    }

    init(_ error: ManaBoxRowError, line: Int) {
        self.init(.error, error.rawValue, line, error.message, [:])
    }

    init(_ warning: ManaBoxRowWarning, line: Int, details: [String: String] = [:]) {
        self.init(.warning, warning.rawValue, line, warning.message, details)
    }

    /// Texts compare by code point.
    public static func == (a: ManaBoxIssue, b: ManaBoxIssue) -> Bool {
        a.severity == b.severity && a.code == b.code && a.line == b.line && PortabilityText.isSame(a.message, b.message)
            && a.details.count == b.details.count && a.details.allSatisfy { PortabilityText.isSame($0.value, b.details[$0.key]) }
    }
}

public struct ManaBoxRow: Sendable, Equatable {
    public enum Status: String, Sendable { case importable, skipped }
    public let line: Int, status: Status
    public let sourceName: String                       // the row's `Name` as written
    public let print: PrintFacts?                       // nil when the row did not resolve
    public let finish: Finish?, condition: Condition?   // nil when the row's own value did not map
    public let copies: Int?

    /// Texts compare by code point.
    public static func == (a: ManaBoxRow, b: ManaBoxRow) -> Bool {
        a.line == b.line && a.status == b.status && PortabilityText.isSame(a.sourceName, b.sourceName) && a.print == b.print
            && a.finish == b.finish && a.condition == b.condition && a.copies == b.copies
    }
}

public struct ManaBoxTotals: Sendable, Equatable {
    public let rowsRead: Int, importableRows: Int, skippedRows: Int, copiesToAdd: Int
    public let groups: Int   // distinct print, finish, and condition among the importable rows
}

public struct ManaBoxPreview: Sendable, Equatable {
    public let complete: Bool, rows: [ManaBoxRow]
    public let issues: [ManaBoxIssue]   // the file's, then the rows' in row order
    public let totals: ManaBoxTotals
}

// The web's messages, held to messages.json by a test.

extension ManaBoxFileIssue {
    var message: String {
        switch self {
        case .fileTooLarge: "The file is larger than 2 MiB. Export one binder at a time."
        case .invalidEncoding: "The file is not UTF-8 text, or it contains a control character."
        case .malformedCSV: "The file is not valid CSV: a quoted field never closes."
        case .unsupportedCSVHeader: "The file is not a ManaBox export: its header is missing or repeats a required column."
        case .tooManyRows: "The file has more than 10,000 rows. Export one binder at a time."
        case .emptyImport: "The file has no card rows."
        case .importTooLarge: "The file adds more than 25,000 copies. Export one binder at a time."
        case .noImportableRows: "No row can be imported."
        }
    }
}

extension ManaBoxRowError {
    var message: String {
        switch self {
        case .malformedRow: "The row has a different number of fields than the header."
        case .invalidQuantity: "The quantity must be a whole number from 1 to 5000."
        case .invalidFinish: "The foil value must be normal, foil, or etched."
        case .invalidCondition: "The condition is not one ManaBox writes."
        case .printNotFound: "No catalog printing matches this row."
        case .ambiguousPrint: "Several catalog printings share this set code and collector number."
        case .printNameMismatch: "The catalog printing with this set code and collector number is a different card."
        case .finishUnavailable: "This printing does not come in this finish."
        }
    }
}

extension ManaBoxRowWarning {
    var message: String {
        switch self {
        case .scryfallIDNotInCatalog: "The Scryfall ID is not in the catalog, so the row was matched by set code and collector number."
        case .languageNotRecorded: "The card's language is not recorded; the copy is stored as its catalog printing."
        case .attributeNotRecorded: "These attributes are not recorded on the copy."
        }
    }
}
