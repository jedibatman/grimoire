// Finds each row's print, as the web's CollectionImportResolver and CatalogPrintLookup do: by
// its Scryfall ID when the catalog holds it, otherwise by set code and collector number when
// exactly one print has them and the row's name is one of its card's.
import Foundation
import GrimoireData

enum ManaBoxResolver {
    /// The rows with their prints, and their issues in row order. The catalog is asked at most
    /// twice, once for the ids and once for the sets of the rows no id resolved.
    static func resolve(_ rows: [ManaBoxMappedRow], in catalog: some PrintCatalog) async throws
        -> (rows: [ManaBoxRow], issues: [ManaBoxIssue]) {
        let mapped = rows.filter { $0.error == nil }
        let ids = Set(mapped.compactMap { CopyID.parse($0.scryfallID) })
        let byID = ids.isEmpty ? [:] : try await catalog.prints(ids: ids)
        func printByID(_ row: ManaBoxMappedRow) -> PrintFacts? { CopyID.parse(row.scryfallID).flatMap { byID[$0] } }
        let byNumber = try await prints(at: Set(mapped.compactMap { printByID($0) == nil ? SetNumber($0) : nil }), in: catalog)

        var resolved: [ManaBoxRow] = []
        var issues: [ManaBoxIssue] = []
        resolved.reserveCapacity(rows.count)
        for row in rows {
            var print: PrintFacts?
            var error = row.error
            var warnings: [ManaBoxIssue] = []
            if error == nil {
                print = printByID(row)
                if print == nil {
                    switch match(row, byNumber) {
                    case .success(let match):
                        print = match
                        if !row.scryfallID.isEmpty { warnings.append(ManaBoxIssue(.scryfallIDNotInCatalog, line: row.line)) }
                    case .failure(let failure): error = failure.error
                    }
                }
                // A print that advertises no finish takes any.
                if let print, let finish = row.finish, !print.finishes.isEmpty, !print.finishes.contains(finish) {
                    error = .finishUnavailable
                }
                warnings += row.warnings
            }
            issues += error.map { [ManaBoxIssue($0, line: row.line)] } ?? warnings
            resolved.append(ManaBoxRow(
                line: row.line, status: error == nil ? .importable : .skipped, sourceName: row.name, print: print,
                finish: row.finish, condition: row.condition, copies: row.copies))
        }
        return (resolved, issues)
    }

    /// A set code and collector number as the web's keys compare them.
    private struct SetNumber: Hashable {
        let setCode: ExactText, number: ExactText

        /// Nil when either is blank, so the row names no print this way.
        init?(_ row: ManaBoxMappedRow) {
            guard PortabilityText.isPresent(row.setCode), PortabilityText.isPresent(row.collectorNumber) else { return nil }
            setCode = ExactText(PortabilityText.setCodeKey(row.setCode))
            number = ExactText(PortabilityText.collectorNumberKey(row.collectorNumber))
        }

        init(_ print: PrintFacts) {
            setCode = ExactText(TextCase.upper(print.setCode))
            number = ExactText(TextCase.lower(print.collectorNumber))
        }
    }

    private struct NoMatch: Error { let error: ManaBoxRowError }

    private static func match(_ row: ManaBoxMappedRow, _ prints: [SetNumber: [PrintFacts]]) -> Result<PrintFacts, NoMatch> {
        guard let matches = SetNumber(row).flatMap({ prints[$0] }), let print = matches.first else {
            return .failure(NoMatch(error: .printNotFound))
        }
        guard matches.count == 1 else { return .failure(NoMatch(error: .ambiguousPrint)) }
        let name = PortabilityText.nameKey(row.name)
        let isNamed = ([print.oracleName] + print.faceNames).contains { PortabilityText.isSame(PortabilityText.nameKey($0), name) }
        return isNamed ? .success(print) : .failure(NoMatch(error: .printNameMismatch))
    }

    private static func prints(at wanted: Set<SetNumber>, in catalog: some PrintCatalog) async throws -> [SetNumber: [PrintFacts]] {
        guard !wanted.isEmpty else { return [:] }
        // A Set<String> keeps one of canonically equivalent codes, the first it is given: an
        // ASCII one, which a catalog's set can have.
        let codes = Set(wanted.map(\.setCode))
        var asked = Set(codes.map(\.text).filter { $0.utf8.allSatisfy { $0 < 0x80 } })
        for code in codes { asked.insert(code.text) }

        var found: [SetNumber: [PrintFacts]] = [:]
        for print in try await catalog.prints(setCodes: asked) {
            let key = SetNumber(print)
            if wanted.contains(key) { found[key, default: []].append(print) }
        }
        return found
    }
}
