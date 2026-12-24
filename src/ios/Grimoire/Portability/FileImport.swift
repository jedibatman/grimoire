// A file being imported, as its sheet shows it, and what the sheet shows of each kind's preview
// (design, Global Constraints, "Screens"). Nothing here imports anything: PortabilityModel does.
import Foundation
import GrimoireData
import GrimoireEvents
import GrimoirePortability
import Observation
import UniformTypeIdentifiers

/// What a preview says, whichever kind of file it is of.
protocol ImportPreview: Sendable {
    static var fileKind: ImportFileKind { get }
    /// The status line while the file is read and planned, until a report takes its place.
    static var readingStatus: String? { get }
    /// Whether nothing stops the import.
    var isComplete: Bool { get }
    /// Copies read for a backup, rows read for a ManaBox file.
    var itemCount: Int { get }
    /// Nil when the file's problem is not one this app has an event token for.
    var issueToken: ImportPreviewed.FileIssue? { get }
}

/// An apply that wrote nothing. The details may hold a path: for "Details" only.
enum ImportFailure: Equatable {
    case safetyBackup(details: String)
    case write(details: String)
}

/// The question an import asks before it starts, about the preview with that version.
struct ImportConfirmation {
    let version: UUID
    let title: String, message: String, action: String
    let isDestructive: Bool
}

/// The status line of the task that runs now, if any.
@MainActor @Observable
final class ProgressStatus {
    private(set) var text: String?
    @ObservationIgnored private var done = 0
    @ObservationIgnored private var run = 0

    /// Starts a task. Its reports may arrive from any thread, out of order, or after `end()`: an
    /// older one never replaces a newer one.
    func start(_ text: String? = nil) -> @Sendable (PortabilityProgress) -> Void {
        end()
        self.text = text
        let run = run
        return { progress in Task { @MainActor in self.show(progress, run) } }
    }

    func end() {
        run += 1
        done = 0
        text = nil
    }

    private func show(_ progress: PortabilityProgress, _ run: Int) {
        guard run == self.run, progress.done >= done else { return }
        done = progress.done
        text = PortabilityStrings.status(progress)
    }
}

/// One file on its way in. It keeps the file's bytes, so another plan or a second try reads them
/// again only when the first read failed.
@MainActor @Observable
final class FileImport<Preview: ImportPreview>: Identifiable {
    enum Stage {
        /// The file is being read, or its bytes planned.
        case reading
        /// The file is elsewhere, such as in iCloud, and is on its way.
        case downloading
        case preview(Preview)
        case refused(ImportFileProblem)
        /// The collection or the catalog could not be read; for "Details" only.
        case failed(details: String)
        /// The sentence for a collection or a catalog that could not be opened.
        case unavailable(String)
    }

    typealias Plan = @Sendable (Data, ImportMode, @escaping @Sendable (PortabilityProgress) -> Void) async throws -> Preview

    /// New for each file, so the sheet can drop what it held for the last one.
    nonisolated let id = UUID()
    /// The file. The URL carries the access the system granted with it, so it can be read again.
    /// Nil when the system's file picker failed to give one.
    let url: URL?
    private(set) var stage = Stage.reading
    private(set) var mode: ImportMode
    /// New for each preview, so that an action can name the one it was shown with.
    private(set) var version = UUID()
    /// The preview shown last, which stays while the same bytes are planned in another mode.
    private(set) var lastPreview: Preview?
    /// Whether the preview took the place of one that no longer held.
    private(set) var isStale = false
    var failure: ImportFailure?
    var confirmation: ImportConfirmation?
    let progress = ProgressStatus()

    @ObservationIgnored private(set) var data: Data?
    /// The last preview recorded, which closing the sheet cancels.
    @ObservationIgnored private var recorded: (mode: ImportMode, complete: Bool)?
    @ObservationIgnored private let files: ImportFileReader
    @ObservationIgnored private let record: @MainActor (any UsageEvent) -> Void
    @ObservationIgnored private let plan: Plan
    @ObservationIgnored private var work: Task<Void, Never>?

    init(
        _ url: URL?, mode: ImportMode, files: ImportFileReader, record: @escaping @MainActor (any UsageEvent) -> Void,
        plan: @escaping Plan
    ) {
        self.url = url
        self.mode = mode
        self.files = files
        self.record = record
        self.plan = plan
    }

    /// The preview on screen; nil while there is none to act on.
    var preview: Preview? { if case .preview(let preview) = stage { preview } else { nil } }

    func refuse(_ sentence: String) { stage = .unavailable(sentence) }
    func refuse(_ problem: ImportFileProblem) { stage = .refused(problem) }

    /// Shows what the file would do, reading it first unless its bytes are held. An earlier
    /// reading or plan still at work never shows.
    func prepare(in mode: ImportMode? = nil) {
        stop()
        if let mode { self.mode = mode }
        stage = .reading
        let version = version, report = progress.start(Preview.readingStatus)
        work = Task { [data, plan, mode = self.mode] in
            do {
                let data = if let data { data } else { try await read(version) }
                let preview = try await plan(data, mode, report)
                guard version == self.version else { return }
                show(preview)
            } catch {
                guard version == self.version else { return }
                progress.end()
                switch error {
                case let problem as ImportFileProblem:
                    stage = .refused(problem)
                    if problem == .tooLarge { recordPreview(complete: false, itemCount: 0, .fileTooLarge) }
                default: stage = .failed(details: String(describing: error))
                }
            }
        }
    }

    private func read(_ version: UUID) async throws -> Data {
        guard let url else { throw ImportFileProblem.unreadable(details: "") }   // refused instead of read
        let data = try await files.read(url, as: Preview.fileKind) { downloading in
            guard version == self.version else { return }
            self.stage = downloading ? .downloading : .reading
        }
        if version == self.version { self.data = data }
        return data
    }

    /// Shows a preview, and records that.
    func show(_ preview: Preview, isStale: Bool = false) {
        reset()
        self.isStale = isStale
        lastPreview = preview
        stage = .preview(preview)
        guard let issue = preview.issueToken else { return }   // no token says what the problem is
        recordPreview(complete: preview.isComplete, itemCount: preview.itemCount, issue)
    }

    private func recordPreview(complete: Bool, itemCount: Int, _ issue: ImportPreviewed.FileIssue) {
        recorded = (mode, complete)
        record(ImportPreviewed(
            kind: Preview.fileKind.eventKind, mode: mode, complete: complete, itemCount: itemCount, fileIssue: issue))
    }

    /// Ends what is being read or planned: nothing of it shows or is recorded any more.
    func stop() {
        work?.cancel()
        reset()
    }

    /// The reader closes the file. Records that when a preview of it was shown.
    func cancel() {
        stop()
        guard let recorded else { return }
        record(ImportCancelled(kind: Preview.fileKind.eventKind, mode: recorded.mode, complete: recorded.complete))
        self.recorded = nil
    }

    private func reset() {
        version = UUID()
        isStale = false
        failure = nil
        confirmation = nil
        progress.end()
    }
}

extension ImportFileKind {
    /// What the system's file picker offers. What a file is, its content says.
    var contentTypes: [UTType] {
        switch self {
        case .backup: [.grimoireBackup, .json]
        case .manaBoxCSV: [.commaSeparatedText, .plainText]
        }
    }

    var eventKind: ImportKind {
        switch self {
        case .backup: .backup
        case .manaBoxCSV: .manaBoxCSV
        }
    }
}

// A backup

/// A backup's preview and the lines of its issues.
struct BackupImportPreview: ImportPreview {
    /// One issue of one copy. A file can have several hundred thousand, so a line is worded only
    /// when it is drawn.
    struct Issue: Identifiable, Sendable {
        enum Kind: Sendable, Equatable { case error(BackupRowError), warning(BackupRowWarning) }

        let id: Int
        let copyIndex: Int
        let kind: Kind

        var isError: Bool { if case .error = kind { true } else { false } }
        var text: String {
            let message = switch kind {
            case .error(let error): BackupMessages.message(for: error)
            case .warning(let warning): BackupMessages.message(for: warning)
            }
            return PortabilityStrings.copyIssue(index: copyIndex, message)
        }
    }

    static let fileKind = ImportFileKind.backup
    static let readingStatus: String? = nil                  // the service counts the copies

    let preview: BackupPreview
    /// Every error, then every warning, each in copy order.
    let issues: [Issue]

    var plan: BackupPlan { preview.plan }
    var isComplete: Bool { plan.complete }
    var itemCount: Int { plan.totals.copiesRead }
    var issueToken: ImportPreviewed.FileIssue? { .init(plan.fileIssue) }
    /// The copies an import adds or updates.
    var changes: Int { plan.totals.copiesToCreate + plan.totals.copiesToUpdate }
    /// The copies an import writes, which its progress counts.
    var writes: Int { changes + plan.totals.copiesToDelete }
    /// A merge must change something; a complete replace always may run.
    var canImport: Bool { isComplete && (plan.mode == .replace || changes > 0) }

    /// Off the main actor, since a file may have 100,000 copies.
    @concurrent
    static func make(_ preview: BackupPreview) async -> BackupImportPreview {
        var found: [(Int, Issue.Kind)] = []
        for row in preview.plan.rows { if let error = row.error { found.append((row.index, .error(error))) } }
        for row in preview.plan.rows { for issue in row.warnings { found.append((row.index, .warning(issue.warning))) } }
        return BackupImportPreview(
            preview: preview,
            issues: found.enumerated().map { Issue(id: $0.offset, copyIndex: $0.element.0, kind: $0.element.1) })
    }

    /// What must be asked before this is imported: always before a replace, and before a merge
    /// that adds another account's copies.
    func confirmation(version: UUID) -> ImportConfirmation? {
        let totals = plan.totals
        if plan.mode == .replace {
            return ImportConfirmation(
                version: version, title: PortabilityStrings.replaceTitle,
                message: PortabilityStrings.replaceMessage(
                    deleted: totals.copiesToDelete, updated: totals.copiesToUpdate, plan.accountChange),
                action: PortabilityStrings.replaceCollection, isDestructive: true)
        }
        guard plan.accountMatch == .other, totals.copiesToCreate > 0 else { return nil }
        return ImportConfirmation(
            version: version, title: PortabilityStrings.otherAccountTitle,
            message: PortabilityStrings.otherAccountMessage(totals.copiesToCreate),
            action: PortabilityStrings.addCopies(totals.copiesToCreate), isDestructive: false)
    }
}

// A ManaBox file

/// A ManaBox file's preview and the lines of its rows, made once for each filter.
struct ManaBoxImportPreview: ImportPreview {
    enum Filter: String, CaseIterable, Identifiable {
        case all = "All", skipped = "Skipped", warnings = "Warnings"
        var id: Self { self }
    }

    struct Row: Identifiable, Sendable {
        struct Issue: Identifiable, Sendable {
            let id: Int
            let text: String
            let isError: Bool
        }

        let id: Int
        let title: String
        let issues: [Issue]
        let isSkipped: Bool
    }

    static let fileKind = ImportFileKind.manaBoxCSV
    static let readingStatus: String? = PortabilityStrings.readingFile

    let preview: ManaBoxPreview
    private let all: [Row], skipped: [Row], warnings: [Row]

    var isComplete: Bool { preview.complete }
    var itemCount: Int { preview.totals.rowsRead }
    var canImport: Bool { isComplete && preview.totals.copiesToAdd > 0 }
    var issueToken: ImportPreviewed.FileIssue? { Self.token(complete: isComplete, code: fileIssue?.code) }
    /// The problem with the whole file: the one issue that names no line.
    var fileIssue: ManaBoxIssue? { preview.issues.first { $0.line == nil } }
    var fileProblem: PortabilityStrings.Problem? {
        fileIssue.map { PortabilityStrings.manaBoxProblem(PortabilityStrings.message($0.message, details: $0.details)) }
    }
    /// The row whose finish and condition the import's `copy_added` carries.
    var firstImportable: ManaBoxRow? { preview.rows.first { $0.status == .importable } }

    func rows(_ filter: Filter) -> [Row] {
        switch filter {
        case .all: all
        case .skipped: skipped
        case .warnings: warnings
        }
    }

    /// `noIssue` only for a complete preview; nil for a code that is not a file-level one.
    static func token(complete: Bool, code: String?) -> ImportPreviewed.FileIssue? {
        if complete { return .noIssue }
        return code.flatMap(ManaBoxFileIssue.init).map { ImportPreviewed.FileIssue($0) }
    }

    /// Off the main actor, since a file may have 10,000 rows.
    @concurrent
    static func make(_ preview: ManaBoxPreview) async -> ManaBoxImportPreview {
        let issues = Dictionary(grouping: preview.issues.filter { $0.line != nil }) { $0.line ?? 0 }
        let rows = preview.rows.enumerated().map { index, row in
            let found = issues[row.line] ?? []
            return Row(
                id: index, title: title(row),
                issues: found.enumerated().map { offset, issue in
                    Row.Issue(
                        id: offset, text: PortabilityStrings.line(row.line, PortabilityStrings.message(issue.message, details: issue.details)),
                        isError: issue.severity == .error)
                },
                isSkipped: row.status == .skipped)
        }
        return ManaBoxImportPreview(
            preview: preview, all: rows, skipped: rows.filter(\.isSkipped),
            warnings: rows.filter { $0.issues.contains { !$0.isError } })
    }

    private static func title(_ row: ManaBoxRow) -> String {
        if row.status == .importable, let print = row.print, let finish = row.finish, let condition = row.condition,
           let copies = row.copies {
            return PortabilityStrings.line(
                row.line,
                "\(print.name) · \(print.setCode) #\(print.collectorNumber) · \(finish.label) · \(condition.label) ×\(countText(copies))")
        }
        return PortabilityStrings.line(row.line, PortabilityStrings.fromFile(row.sourceName))
    }
}
