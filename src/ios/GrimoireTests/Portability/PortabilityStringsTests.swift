// The words of the import and export screens, exactly as the design's Global Constraints
// ("Screens" and "Messages") give them, with one for each count of one.
import Foundation
import GrimoirePortability
import Testing

@testable import Grimoire

struct PortabilityStringsTests {
    @MainActor @Test func theScreenSaysWhatTheDesignSays() {
        #expect(PortabilityStrings.title == "Import And Export")
        #expect(PortabilityStrings.backupSection == "Backup")
        #expect(PortabilityStrings.exportBackup == "Export Backup")
        #expect(PortabilityStrings.importBackup == "Import Backup")
        #expect(PortabilityStrings.shareBackup == "Share Backup")
        #expect(
            PortabilityStrings.backupFooter
                == "A backup holds every copy in your collection. Restore it here or on the Grimoire website.")
        #expect(PortabilityStrings.manaBoxSection == "ManaBox")
        #expect(PortabilityStrings.importManaBox == "Import ManaBox CSV")
        #expect(
            PortabilityStrings.manaBoxFooter
                == "Adds the cards in a ManaBox collection, binder, or list export. Nothing is changed or removed.")
        #expect(PortabilityStrings.labSection == "For The Recognition Lab")
        #expect(PortabilityStrings.exportUsageLog == "Export Usage Log")
        #expect(
            PortabilityStrings.labFooter
                == "Usage events stay on this iPhone unless you export them. They hold no card names or notes.")
        #expect(PortabilityStrings.downloading == "Downloading the file…")
        #expect(CollectionEmptyState.message == "Add cards from Search, or import a backup or a ManaBox export.")
        #expect(CollectionEmptyState.importTitle == "Import Cards")
    }

    @Test(arguments: [
        ("web", 1_204, "From the website · Exported Dec 8, 2026 · 1,204 copies"),
        ("ios", 1, "From an iPhone · Exported Dec 8, 2026 · 1 copy"),
        ("android", 0, "From android · Exported Dec 8, 2026 · 0 copies"),
    ])
    @MainActor func theHeaderSaysWhereABackupIsFrom(_ source: String, _ count: Int, _ expected: String) throws {
        let date = Date(timeIntervalSince1970: 1_796_724_900)
        let utc = try #require(TimeZone(identifier: "UTC"))
        #expect(PortabilityStrings.header(source: source, exportedAt: date, copyCount: count, timeZone: utc) == expected)
        // The day is the phone's, not the file's.
        let kiritimati = try #require(TimeZone(identifier: "Pacific/Kiritimati"))
        #expect(PortabilityStrings.header(source: "ios", exportedAt: date, copyCount: 2, timeZone: kiritimati).contains("Dec 9"))
    }

    @Test func modesAndCaptions() {
        #expect(PortabilityStrings.merge == "Merge")
        #expect(PortabilityStrings.replace == "Replace")
        #expect(PortabilityStrings.mergeCaption == "Adds new copies and updates changed ones. Nothing is removed.")
        #expect(
            PortabilityStrings.replaceCaption
                == "Makes your collection match the backup exactly. Copies not in the backup are deleted.")
        #expect(PortabilityStrings.keptCaption == "Newer on this iPhone")
        #expect(PortabilityStrings.nothingNew == "Everything in this backup is already in your collection.")
        #expect(PortabilityStrings.copyIssue(index: 1_203, "Bad.") == "Copy 1,204: Bad.")
    }

    @Test func actionsTakeTheSingular() {
        #expect(PortabilityStrings.importCopies(0) == "Import 0 Copies")
        #expect(PortabilityStrings.importCopies(1) == "Import 1 Copy")
        #expect(PortabilityStrings.importCopies(25_000) == "Import 25,000 Copies")
        #expect(PortabilityStrings.addCopies(1) == "Add 1 Copy")
        #expect(PortabilityStrings.addCopies(1_204) == "Add 1,204 Copies")
        #expect(PortabilityStrings.replaceCollection == "Replace Collection")
        #expect(ManaBoxImportPreview.Filter.allCases.map(\.rawValue) == ["All", "Skipped", "Warnings"])
    }

    @Test func theReplaceConfirmationNamesWhatItDoes() {
        let end = " A backup of your current collection is saved first, in Files › On My iPhone › Grimoire › Safety Backups."
        #expect(PortabilityStrings.replaceTitle == "Replace Your Collection?")
        #expect(
            PortabilityStrings.replaceMessage(deleted: 1_200, updated: 3_400, .keeps)
                == "1,200 copies not in the backup will be deleted and 3,400 will be changed to match it.\(end)")
        #expect(
            PortabilityStrings.replaceMessage(deleted: 1, updated: 1, .binds)
                == "1 copy not in the backup will be deleted and 1 will be changed to match it.\(end)")
        #expect(
            PortabilityStrings.replaceMessage(deleted: 0, updated: 2, .moves)
                == "0 copies not in the backup will be deleted and 2 will be changed to match it.\(end) This iPhone will then follow the backup's Grimoire account.")
        #expect(
            PortabilityStrings.replaceMessage(deleted: 0, updated: 2, .unbinds)
                == "0 copies not in the backup will be deleted and 2 will be changed to match it.\(end) This iPhone will then follow no Grimoire account.")
    }

    @Test func anotherAccountsConfirmationTakesTheSingular() {
        #expect(PortabilityStrings.otherAccountTitle == "Add Copies From Another Account?")
        #expect(
            PortabilityStrings.otherAccountMessage(1_204)
                == "1,204 copies will be added as new copies, and merging this backup again will add them again.")
        #expect(
            PortabilityStrings.otherAccountMessage(1)
                == "1 copy will be added as a new copy, and merging this backup again will add it again.")
    }

    @Test func resultsTakeTheSingular() {
        #expect(PortabilityStrings.exported(1_204) == "Exported 1,204 copies.")
        #expect(PortabilityStrings.exported(1) == "Exported 1 copy.")
        #expect(PortabilityStrings.imported(1) == "Imported 1 copy.")
        #expect(PortabilityStrings.imported(2_500) == "Imported 2,500 copies.")
        #expect(PortabilityStrings.merged(created: 1_000, updated: 1) == "Backup merged: 1,000 added, 1 updated.")
        #expect(
            PortabilityStrings.replaced(created: 2, updated: 1_001, deleted: 40)
                == "Collection replaced: 2 added, 1,001 updated, 40 deleted.")
        #expect(PortabilityStrings.saving(0, of: 412) == "Saving 0 of 412 copies")
        #expect(PortabilityStrings.saving(0, of: 1) == "Saving 0 of 1 copy")
        #expect(PortabilityStrings.savingFirst(of: 25_000) == "Saving 0 of 25,000 copies")
        #expect(PortabilityStrings.savingFirst(of: 0) == "Saving…")
        #expect(PortabilityStrings.readingFile == "Reading the file…")
        #expect(PortabilityStrings.savingAll(1) == "Saving 1 copy…")
        #expect(PortabilityStrings.savingAll(2_500) == "Saving 2,500 copies…")
        #expect(
            PortabilityStrings.staleBackup
                == "Your collection or its card details changed since the preview. Check the new preview, then import again.")
        #expect(
            PortabilityStrings.staleManaBox
                == "Card details were updated since the preview. Check the new preview, then import again.")
    }

    private typealias Problem = PortabilityStrings.Problem

    @Test func problemsSayWhatHappened() {
        #expect(
            PortabilityStrings.exportFailed
                == Problem(title: "Couldn't Export Your Collection", message: "The backup file could not be written."))
        #expect(
            PortabilityStrings.safetyBackupFailed
                == Problem(
                    title: "Nothing Was Replaced",
                    message: "Grimoire couldn't save a backup of your current collection, so it didn't replace anything."))
        #expect(
            PortabilityStrings.writeFailed
                == Problem(
                    title: "Nothing Was Imported", message: "The import couldn't be saved. Your collection is unchanged."))
        #expect(
            PortabilityStrings.downloadFailed
                == Problem(
                    title: "This File Couldn't Be Downloaded", message: "Check your internet connection, then try again."))
        #expect(
            PortabilityStrings.unreadable
                == Problem(
                    title: "This File Couldn't Be Opened",
                    message: "Grimoire couldn't read the file. Choose it again, or choose another file."))
        #expect(
            PortabilityStrings.previewFailed
                == Problem(title: "Couldn't Prepare the Preview", message: "Nothing was imported. Try again."))
        #expect(PortabilityStrings.message("Why.", details: [:]) == "Why.")
        #expect(PortabilityStrings.message("Why.", details: ["missing": "", "duplicated": "Name"]) == "Why.\nRepeated columns: Name")
        #expect(
            PortabilityStrings.message("Why.", details: ["new": "x", "missing": "Foil", "language": "de", "attributes": "Proxy", "duplicated": "Name"])
                == "Why.\nAttributes: Proxy\nRepeated columns: Name\nLanguage: de\nMissing columns: Foil\nnew: x")
        #expect(PortabilityStrings.manaBoxProblem("Why.") == Problem(title: "This File Can't Be Imported", message: "Why."))
        #expect(PortabilityStrings.tryAgain == "Try Again")
        #expect(PortabilityStrings.chooseAnotherFile == "Choose Another File")
        #expect(PortabilityStrings.details == "Details")
    }

    @Test func everyBackupFileIssueHasItsPanel() {
        let titles: [BackupFileIssue: String] = [
            .invalidEncoding: "Not A Grimoire Backup", .unsupportedFormat: "Not A Grimoire Backup",
            .newerVersion: "Backup From A Newer Version", .malformedJSON: "Backup Is Damaged",
            .unsupportedVersion: "Backup Is Damaged", .invalidDocument: "Backup Is Damaged",
            .duplicateCopyID: "Backup Is Damaged", .fileTooLarge: "Backup Is Too Large",
            .tooManyCopies: "Backup Is Too Large", .noImportableCopies: "Nothing To Import",
        ]
        for issue in BackupFileIssue.allCases {
            let problem = PortabilityStrings.problem(issue)
            #expect(problem?.title == titles[issue], "\(issue)")
            #expect(problem == nil || problem?.message == BackupMessages.message(for: issue))
        }
        #expect(PortabilityStrings.problem(.rowErrorsBlockReplace) == nil)
    }
}
