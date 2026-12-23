// Previews a ManaBox CSV export as the web does (design, Decision 9): the web's file-level
// checks in its order, its row rules, and its totals.
import Foundation

public enum ManaBoxImporter {
    /// The web's message for each code, `catalog_not_synced` included, which the phone never reports.
    public static let messages: [String: String] = {
        var messages = ["catalog_not_synced": "The card catalog has not been synchronized yet, so no row can be matched."]
        for issue in ManaBoxFileIssue.allCases { messages[issue.rawValue] = issue.message }
        for error in ManaBoxRowError.allCases { messages[error.rawValue] = error.message }
        for warning in ManaBoxRowWarning.allCases { messages[warning.rawValue] = warning.message }
        return messages
    }()

    /// What importing the file would add. Throws only when the catalog cannot be read.
    public static func preview(_ data: Data, catalog: some PrintCatalog) async throws -> ManaBoxPreview {
        switch read(data) {
        case .refused(let issue):
            return assemble([], [], fileIssue: issue)
        case .rows(let mapped):
            let (rows, issues) = try await ManaBoxResolver.resolve(mapped, in: catalog)
            let importable = rows.filter { $0.status == .importable }
            let copies = importable.reduce(0) { $0 + ($1.copies ?? 0) }
            let fileIssue: ManaBoxFileIssue? = copies > ManaBoxLimits.maxCopies ? .importTooLarge
                : importable.isEmpty ? .noImportableRows
                : nil
            return assemble(rows, issues, fileIssue: fileIssue.map { ManaBoxIssue($0) })
        }
    }

    private enum Reading {
        case refused(ManaBoxIssue)
        case rows([ManaBoxMappedRow])
    }

    /// The part that needs no catalog. The whole file is read before its header is judged, so a
    /// quote that never closes comes before every later problem.
    private static func read(_ data: Data) -> Reading {
        func refused(_ issue: ManaBoxFileIssue, _ details: [String: String] = [:]) -> Reading {
            .refused(ManaBoxIssue(issue, details: details))
        }

        guard data.count <= ManaBoxLimits.maxFileBytes else { return refused(.fileTooLarge) }
        guard var reader = CSVReader(data) else { return refused(.invalidEncoding) }
        let first = reader.next()
        var records: [CSVRecord] = []
        var count = 0
        while let record = reader.next() {
            count += 1
            if count <= ManaBoxLimits.maxRows { records.append(record) }
        }
        guard reader.unterminatedQuoteLine == nil else { return refused(.malformedCSV) }
        guard let first else { return refused(.emptyImport) }
        switch ManaBoxHeader.recognize(first.fields) {
        case .unsupported(let missing, let duplicated):
            func names(_ columns: [ManaBoxColumn]) -> String { columns.map(\.rawValue).joined(separator: ", ") }
            return refused(.unsupportedCSVHeader, ["missing": names(missing), "duplicated": names(duplicated)])
        case .supported(let header):
            guard count <= ManaBoxLimits.maxRows else { return refused(.tooManyRows) }
            guard count > 0 else { return refused(.emptyImport) }
            return .rows(records.map { ManaBoxMapping.map($0, header) })
        }
    }

    private static func assemble(_ rows: [ManaBoxRow], _ issues: [ManaBoxIssue], fileIssue: ManaBoxIssue?) -> ManaBoxPreview {
        struct Group: Hashable { let id: UUID?, finish: String?, condition: String? }
        let importable = rows.filter { $0.status == .importable }
        let groups = Set(importable.map { Group(id: $0.print?.id, finish: $0.finish?.rawValue, condition: $0.condition?.rawValue) })
        return ManaBoxPreview(
            complete: fileIssue == nil, rows: rows, issues: (fileIssue.map { [$0] } ?? []) + issues,
            totals: ManaBoxTotals(
                rowsRead: rows.count, importableRows: importable.count, skippedRows: rows.count - importable.count,
                copiesToAdd: importable.reduce(0) { $0 + ($1.copies ?? 0) }, groups: groups.count))
    }
}
