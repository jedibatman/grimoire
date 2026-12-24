// Every shared ManaBox case the phone runs. The outcomes are all in
// src/contracts/manabox-csv/v1/cases.json, recorded from the web.
import Foundation
import Testing
@testable import GrimoirePortability

@Suite struct ManaBoxCasesTests {
    @Test func everyPhoneCaseHasItsExpectedOutcome() async throws {
        try await Self.checkEveryPhoneCase(with: try FixturePrintCatalog(folder: ManaBoxContract.folder))
    }

    static func checkEveryPhoneCase(with catalog: some PrintCatalog) async throws {
        let contract = try ManaBoxContract.load()
        var ran: [String] = []
        for item in contract.phoneCases {
            do {
                let preview = try await ManaBoxImporter.preview(try item.file.data(in: ManaBoxContract.self), catalog: catalog)
                check(preview, item.expect, Comment(rawValue: item.name))
            } catch {
                Issue.record(error, "\(item.name)")
            }
            ran.append(item.name)
        }
        #expect(ran.count == 22)
        #expect(contract.cases.count == 23)
        #expect(ran.contains("non-ascii") && ran.contains("long-s-header"))
    }

    private static func check(_ preview: ManaBoxPreview, _ expect: ManaBoxExpectation, _ name: Comment) {
        // Every member of an expectation is compared below; a new one must be added here.
        #expect(Set(Mirror(reflecting: expect).children.compactMap(\.label)) == ["complete", "fileIssue", "rows", "issues", "totals"])
        #expect(preview.complete == expect.complete, name)
        #expect(preview.issues.filter { $0.line == nil }.map(\.code) == (expect.fileIssue.map { [$0] } ?? []), name)
        #expect(preview.rows.map(shown) == expect.rows, name)
        #expect(preview.issues.map {
            ExpectedManaBoxIssue(severity: $0.severity.rawValue, code: $0.code, line: $0.line, details: $0.details)
        } == expect.issues, name)
        // The compares above take canonically equivalent texts as equal.
        #expect(PortabilityText.isSame("\(preview.rows.map(shown))", "\(expect.rows)"), name)
        for (issue, expected) in zip(preview.issues, expect.issues) {
            for (key, value) in expected.details { #expect(PortabilityText.isSame(issue.details[key], value), name) }
        }
        #expect(preview.issues.allSatisfy { ManaBoxImporter.messages[$0.code] == $0.message }, name)
        let totals = preview.totals
        #expect(ExpectedManaBoxTotals(
            rowsRead: totals.rowsRead, importableRows: totals.importableRows, skippedRows: totals.skippedRows,
            copiesToAdd: totals.copiesToAdd, groups: totals.groups) == expect.totals, name)
    }

    private static func shown(_ row: ManaBoxRow) -> ExpectedManaBoxRow {
        ExpectedManaBoxRow(
            line: row.line, status: row.status.rawValue, printId: row.status == .importable ? row.print.map { CopyID.text($0.id) } : nil,
            setCode: row.print?.setCode, collectorNumber: row.print?.collectorNumber, finish: row.finish?.rawValue,
            condition: row.condition?.rawValue, copies: row.copies)
    }

    // Messages

    @Test func theMessagesAreTheWebs() throws {
        let shared = try JSONDecoder().decode([String: String].self, from: ContractFixtures.data("\(ManaBoxContract.folder)/messages.json"))
        #expect(shared.count == 20)
        #expect(ManaBoxImporter.messages == shared)
    }

    /// The phone reports every code the web does but `catalog_not_synced`.
    @Test func everyCodeHasAMessage() {
        let codes = ManaBoxFileIssue.allCases.map(\.rawValue) + ManaBoxRowError.allCases.map(\.rawValue)
            + ManaBoxRowWarning.allCases.map(\.rawValue)
        #expect(codes.count == 19)
        #expect(Set(codes).union(["catalog_not_synced"]) == Set(ManaBoxImporter.messages.keys))
    }
}
