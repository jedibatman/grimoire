// The file-issue token an `import_previewed` event carries (`ios-application` requirement
// "Portability Usage Events"): each backup and ManaBox file-level code's own, and `none` only
// for a file without a problem.
import GrimoireEvents
import GrimoirePortability
import Testing

@testable import Grimoire

struct PortabilityEventMappingTests {
    typealias Token = ImportPreviewed.FileIssue

    @Test(arguments: BackupFileIssue.allCases)
    func eachBackupFileIssueHasItsOwnToken(_ issue: BackupFileIssue) {
        #expect(Token(issue).rawValue == issue.rawValue)
        #expect(Token(issue) != .noIssue)
    }

    @Test(arguments: ManaBoxFileIssue.allCases)
    func eachManaBoxFileIssueHasItsOwnToken(_ issue: ManaBoxFileIssue) {
        #expect(Token(issue).rawValue == issue.rawValue)
        #expect(Token(issue) != .noIssue)
    }

    @Test func noFileIssueIsNone() {
        #expect(Token(nil as BackupFileIssue?) == .noIssue)
        #expect(Token(nil as ManaBoxFileIssue?) == .noIssue)
        #expect(Token.noIssue.rawValue == "none")
    }

    @Test func everyTokenHasAFileIssueButNone() {
        let used = Set(BackupFileIssue.allCases.map { Token($0) } + ManaBoxFileIssue.allCases.map { Token($0) })
        #expect(used == Set(Token.allCases).subtracting([.noIssue]))
    }
}
