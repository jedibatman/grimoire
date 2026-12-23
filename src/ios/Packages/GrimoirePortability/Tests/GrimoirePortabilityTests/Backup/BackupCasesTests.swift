// Every shared backup case the phone runs, read and planned against plain copies. The outcomes
// are all in src/contracts/collection-backup/v1/cases.json.
import Foundation
import GrimoireData
import Testing
@testable import GrimoirePortability

@Suite struct BackupCasesTests {
    @Test func everyPhoneCaseHasItsExpectedOutcome() async throws {
        try await Self.checkEveryPhoneCase(with: try FixturePrintCatalog(folder: BackupContract.folder))
    }

    static func checkEveryPhoneCase(with catalog: some PrintCatalog) async throws {
        let contract = try BackupContract.load()
        var ran = 0
        for item in contract.phoneCases {
            do {
                try await check(item, of: contract, catalog)
            } catch {
                Issue.record(error, "\(item.name)")
            }
            ran += 1
        }
        #expect(ran == 70)
    }

    private static func check(_ item: BackupCase, of contract: BackupContract, _ catalog: some PrintCatalog) async throws {
        let expect = item.expect, name = Comment(rawValue: item.name)
        let mode = try #require(BackupMode(rawValue: item.mode), name)
        let before = try BackupContract.copies(item.before)
        let document = BackupReader.read(try item.file.data(in: BackupContract.self))
        let prints = try await catalog.prints(ids: Set(document.rows.compactMap(\.copy?.catalogPrintID)))
        let plan = BackupPlanner.plan(
            document, mode: mode, boundAccount: contract.marker(item.boundBefore), prints: prints, current: before, now: contract.now)
        check(plan, item, of: contract)

        if let after = expect.after {
            let expected = ExpectedCopies(
                after: try BackupContract.copies(after), freshIDs: expect.freshIds, fileIDs: Set(document.rows.compactMap(\.copyID)),
                before: before)
            #expect(expected.differences(from: try plan.applied(to: before)) == [], name)
        }
        for written in plan.rows.compactMap(\.written) {
            #expect(written.normalized().isSame(as: written), name)
        }
    }

    /// Everything the case says of a plan, on its own or in a preview.
    static func check(_ plan: BackupPlan, _ item: BackupCase, of contract: BackupContract) {
        let expect = item.expect, name = Comment(rawValue: item.name)
        // Every member of an expectation is compared below; a new one must be added here.
        #expect(Set(Mirror(reflecting: expect).children.compactMap(\.label)) == [
            "complete", "fileIssue", "fileIssueDetails", "rows", "totals", "after", "otherOwnerAfter", "boundAfter", "recordedFreshIds",
        ])
        #expect(plan.complete == expect.complete, name)
        #expect(plan.fileIssue?.rawValue == expect.fileIssue, name)
        #expect(plan.fileIssueDetails == expect.fileIssueDetails ?? [:], name)
        #expect(plan.rows.map(shown) == expect.rows, name)
        #expect(shown(plan.totals) == expect.totals, name)
        #expect(plan.accountAfter == contract.marker(item.boundAfter), name)
        #expect(expect.otherOwnerAfter == nil, name)

        // The case leaves a collection exactly when its plan is complete.
        #expect((expect.after != nil) == expect.complete, name)
    }

    private static func shown(_ row: BackupPlannedRow) -> ExpectedBackupRow {
        let details = row.warnings.filter { !$0.details.isEmpty }.map { ($0.warning.rawValue, $0.details) }
        return ExpectedBackupRow(
            index: row.index, action: row.action.rawValue, restoredCopyId: row.restoredCopyID.map(CopyID.text),
            issues: (row.error.map { [$0.rawValue] } ?? []) + row.warnings.map(\.warning.rawValue),
            details: details.isEmpty ? nil : Dictionary(uniqueKeysWithValues: details))
    }

    private static func shown(_ totals: BackupTotals) -> ExpectedBackupTotals {
        ExpectedBackupTotals(
            copiesRead: totals.copiesRead, copiesToCreate: totals.copiesToCreate, copiesToUpdate: totals.copiesToUpdate,
            copiesUnchanged: totals.copiesUnchanged, copiesKeptNewer: totals.copiesKeptNewer, copiesSkipped: totals.copiesSkipped,
            copiesToDelete: totals.copiesToDelete)
    }
}
