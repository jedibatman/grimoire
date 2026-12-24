// The sentences the phone shows for each backup issue: change 2's own, read from its design's
// tables, but for the one case where the phone's outcome differs.
import Foundation
import Testing
@testable import GrimoirePortability

@Suite struct BackupMessagesTests {
    private static let phoneWording =
        "This print isn't in this iPhone's card catalog. The copy keeps its print and has no price here."

    /// The Message column by code, from the tables of change add-collection-backup-format's design.
    private func designMessages() throws -> [String: String] {
        let repository = ContractFixtures.root.deletingLastPathComponent().deletingLastPathComponent()
        let design = repository.appending(path: "openspec/changes/archive/2026-12-18-add-collection-backup-format/design.md")
        var messages: [String: String] = [:]
        var isIssueTable = false
        for line in try String(contentsOf: design, encoding: .utf8).split(separator: "\n", omittingEmptySubsequences: false) {
            if line.hasPrefix("### ") {
                isIssueTable = ["### File-Level Issues", "### Row Errors", "### Row Warnings"].contains(line)
            }
            guard isIssueTable, line.hasPrefix("|") else { continue }
            let cells = line.split(separator: "|").map { $0.trimmingCharacters(in: .whitespaces) }
            // The code is the first cell in backticks; the header and rule rows have none.
            guard let code = cells.first(where: { $0.hasPrefix("`") && $0.hasSuffix("`") }), let message = cells.last else { continue }
            #expect(messages.updateValue(message, forKey: code.replacing("`", with: "")) == nil)
        }
        return messages
    }

    @Test func everyMessageIsChangeTwosButOne() throws {
        var expected = try designMessages()
        #expect(expected.count == 12 + 12 + 6)
        #expect(expected.removeValue(forKey: "catalog_not_synced") != nil)   // the phone never gives it
        #expect(expected.updateValue(Self.phoneWording, forKey: "print_not_in_catalog") != nil)

        var shown: [String: String] = [:]
        for issue in BackupFileIssue.allCases { shown[issue.rawValue] = BackupMessages.message(for: issue) }
        for error in BackupRowError.allCases { shown[error.rawValue] = BackupMessages.message(for: error) }
        for warning in BackupRowWarning.allCases { shown[warning.rawValue] = BackupMessages.message(for: warning) }
        #expect(Set(shown.keys) == Set(expected.keys))
        for (code, message) in expected {
            #expect(PortabilityText.isSame(shown[code], message), "\(code): \(shown[code] ?? "none")")
        }
    }
}
