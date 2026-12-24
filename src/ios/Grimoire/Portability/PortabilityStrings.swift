// The words of the Import And Export screen, its two import sheets, and their results (design,
// Global Constraints, "Screens" and "Messages"). A backup's own messages are BackupMessages', a
// ManaBox file's ManaBoxImporter's. A count of one takes the singular; numbers have en-US grouping.
import Foundation
import GrimoirePortability

enum PortabilityStrings {
    // The screen

    static let title = "Import And Export"
    static let backupSection = "Backup"
    static let exportBackup = "Export Backup"
    static let importBackup = "Import Backup"
    static let shareBackup = "Share Backup"
    static let backupFooter = "A backup holds every copy in your collection. Restore it here or on the Grimoire website."
    static let manaBoxSection = "ManaBox"
    static let importManaBox = "Import ManaBox CSV"
    static let manaBoxFooter =
        "Adds the cards in a ManaBox collection, binder, or list export. Nothing is changed or removed."
    static let labSection = "For The Recognition Lab"
    static let exportUsageLog = "Export Usage Log"
    static let labFooter = "Usage events stay on this iPhone unless you export them. They hold no card names or notes."

    // Status lines

    static let downloading = "Downloading the file…"
    /// A ManaBox file's two status lines. Its service reports no progress, so they hold no count
    /// that would never move.
    static let readingFile = "Reading the file…"
    static func savingAll(_ count: Int) -> String { "Saving \(copies(count))…" }

    static func status(_ progress: PortabilityProgress) -> String {
        switch progress.phase {
        case .reading: "Reading \(countText(progress.done)) of \(copies(progress.total))"
        case .saving: saving(progress.done, of: progress.total)
        case .exporting: "Writing \(countText(progress.done)) of \(copies(progress.total))"
        }
    }

    static func saving(_ done: Int, of total: Int) -> String { "Saving \(countText(done)) of \(copies(total))" }

    /// Before the first copy is written. A replace may have none to write, only a safety backup.
    static func savingFirst(of total: Int) -> String { total > 0 ? saving(0, of: total) : "Saving…" }

    // A backup's preview

    /// "From the website · Exported Dec 8, 2026 · 1,204 copies", the date in the phone's time zone.
    @MainActor static func header(source: String, exportedAt: Date?, copyCount: Int, timeZone: TimeZone = .current) -> String {
        let origin = switch source {
        case "web": "From the website"
        case "ios": "From an iPhone"
        default: "From \(source)"
        }
        let date = exportedAt.map { "Exported \($0.formatted(CardDetailModel.dateStyle(timeZone: timeZone)))" }
        return [origin, date, copies(copyCount)].compactMap(\.self).joined(separator: " · ")
    }

    static let merge = "Merge"
    static let replace = "Replace"
    static let mergeCaption = "Adds new copies and updates changed ones. Nothing is removed."
    static let replaceCaption =
        "Makes your collection match the backup exactly. Copies not in the backup are deleted."
    static let keptCaption = "Newer on this iPhone"
    static let nothingNew = "Everything in this backup is already in your collection."

    /// What the import does to the account the phone follows, or with another account's copies.
    static func accountNote(_ plan: BackupPlan) -> String? {
        guard plan.complete else { return nil }
        if plan.mode == .merge, plan.accountMatch == .other {
            return "This backup is from a different Grimoire account than the one this iPhone follows, so its copies will be added as new copies. Merging it again will add them again."
        }
        return switch plan.accountChange {
        case .keeps: nil
        case .binds:
            "This iPhone will start following the Grimoire account this backup is from. Its own backups will name that account, and merging a backup from any other account will add those copies as new."
        case .moves:
            "This backup is from a different Grimoire account than the one this iPhone follows. Replacing makes this iPhone follow the backup's account instead."
        case .unbinds:
            "This backup doesn't name a Grimoire account. Replacing makes this iPhone stop following the account it follows now."
        }
    }

    static func copyIssue(index: Int, _ message: String) -> String { "Copy \(countText(index + 1)): \(message)" }

    // The filled actions and their confirmations

    static func importCopies(_ count: Int) -> String { count == 1 ? "Import 1 Copy" : "Import \(countText(count)) Copies" }
    static let replaceCollection = "Replace Collection"

    static let replaceTitle = "Replace Your Collection?"
    static func replaceMessage(deleted: Int, updated: Int, _ change: BackupAccountChange) -> String {
        let account = switch change {
        case .moves: " This iPhone will then follow the backup's Grimoire account."
        case .unbinds: " This iPhone will then follow no Grimoire account."
        case .keeps, .binds: ""
        }
        return "\(copies(deleted)) not in the backup will be deleted and \(countText(updated)) will be changed to match it. A backup of your current collection is saved first, in Files › On My iPhone › Grimoire › Safety Backups.\(account)"
    }

    static let otherAccountTitle = "Add Copies From Another Account?"
    static func otherAccountMessage(_ count: Int) -> String {
        count == 1
            ? "1 copy will be added as a new copy, and merging this backup again will add it again."
            : "\(countText(count)) copies will be added as new copies, and merging this backup again will add them again."
    }
    static func addCopies(_ count: Int) -> String { count == 1 ? "Add 1 Copy" : "Add \(countText(count)) Copies" }

    // A ManaBox file's preview

    static func line(_ line: Int, _ text: String) -> String { "Line \(countText(line)): \(text)" }

    /// An issue's message, and under it a line for each of its details that says anything, in the
    /// web's words and the server's order.
    static func message(_ message: String, details: [String: String]) -> String {
        let lines = details.sorted { $0.key < $1.key }.filter { !$0.value.isEmpty }
            .map { "\(detailLabels[$0.key] ?? $0.key): \(fromFile($0.value))" }
        return ([message] + lines).joined(separator: "\n")
    }

    private static let detailLabels = [
        "missing": "Missing columns", "duplicated": "Repeated columns", "language": "Language", "attributes": "Attributes",
    ]

    /// Text that a file holds, which may be megabytes long or meant to mislead: its first 255 code
    /// points, with a space for each line break, control character, and bidirectional control.
    static func fromFile(_ text: String) -> String {
        var shown = String.UnicodeScalarView()
        for scalar in text.unicodeScalars.prefix(255) {
            let isHidden = switch scalar.properties.generalCategory {
            case .control, .lineSeparator, .paragraphSeparator: true
            default: scalar.properties.isBidiControl
            }
            shown.append(isHidden ? " " : scalar)
        }
        return String(shown)
    }

    // Results

    static func exported(_ count: Int) -> String { "Exported \(copies(count))." }
    static func merged(created: Int, updated: Int) -> String {
        "Backup merged: \(countText(created)) added, \(countText(updated)) updated."
    }
    static func replaced(created: Int, updated: Int, deleted: Int) -> String {
        "Collection replaced: \(countText(created)) added, \(countText(updated)) updated, \(countText(deleted)) deleted."
    }
    static func imported(_ count: Int) -> String { "Imported \(copies(count))." }

    static let staleBackup =
        "Your collection or its card details changed since the preview. Check the new preview, then import again."
    static let staleManaBox = "Card details were updated since the preview. Check the new preview, then import again."

    // Problems

    struct Problem: Equatable {
        let title: String, message: String
    }

    static let tryAgain = "Try Again"
    static let chooseAnotherFile = "Choose Another File"
    static let details = "Details"

    static let exportFailed = Problem(
        title: "Couldn't Export Your Collection", message: "The backup file could not be written.")
    static let safetyBackupFailed = Problem(
        title: "Nothing Was Replaced",
        message: "Grimoire couldn't save a backup of your current collection, so it didn't replace anything.")
    static let writeFailed = Problem(
        title: "Nothing Was Imported", message: "The import couldn't be saved. Your collection is unchanged.")
    static let downloadFailed = Problem(
        title: "This File Couldn't Be Downloaded", message: "Check your internet connection, then try again.")
    static let unreadable = Problem(
        title: "This File Couldn't Be Opened",
        message: "Grimoire couldn't read the file. Choose it again, or choose another file.")
    static let previewFailed = Problem(title: "Couldn't Prepare the Preview", message: "Nothing was imported. Try again.")

    /// The panel for a backup's file issue; nil for the one that Replace shows above its counts.
    static func problem(_ issue: BackupFileIssue) -> Problem? {
        let title: String? = switch issue {
        case .invalidEncoding, .unsupportedFormat: "Not A Grimoire Backup"
        case .newerVersion: "Backup From A Newer Version"
        case .malformedJSON, .unsupportedVersion, .invalidDocument, .duplicateCopyID: "Backup Is Damaged"
        case .fileTooLarge, .tooManyCopies: "Backup Is Too Large"
        case .noImportableCopies: "Nothing To Import"
        case .rowErrorsBlockReplace: nil
        }
        return title.map { Problem(title: $0, message: BackupMessages.message(for: issue)) }
    }

    static func manaBoxProblem(_ message: String) -> Problem {
        Problem(title: "This File Can't Be Imported", message: message)
    }

    // Counts

    static func copies(_ count: Int) -> String { count == 1 ? "1 copy" : "\(countText(count)) copies" }
}
