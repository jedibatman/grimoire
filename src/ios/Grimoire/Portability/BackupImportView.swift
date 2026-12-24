// The Import Backup sheet (design, Global Constraints, "Screens"): what the file is, what
// importing it would do to the collection and to the account the phone follows, Merge or Replace,
// the counts, the filled action, and every issue. It takes everything from `model`, since its
// window inherits no environment.
import GrimoireData
import GrimoirePortability
import SwiftUI

struct BackupImportView: View {
    let model: PortabilityModel

    @State private var choosingFile = false

    var body: some View {
        Group {
            if let shown = model.backupImport {
                BackupImportContent(model: model, shown: shown) { choosingFile = true }
                    .id(shown.id)
            } else {
                Color.clear                                  // the sheet is on its way out
            }
        }
        .importSheet(title: PortabilityStrings.importBackup, model: model) { model.cancelBackupImport() }
        // Outside the content, which a chosen file replaces.
        .fileImporter(isPresented: $choosingFile, allowedContentTypes: ImportFileKind.backup.contentTypes) { model.chooseBackup($0) }
    }
}

private struct BackupImportContent: View {
    private static let top = "top"

    let model: PortabilityModel
    let shown: PortabilityModel.BackupImport
    let chooseFile: () -> Void

    var body: some View {
        ScrollViewReader { scroll in
            List {
                if let failure = shown.failure {
                    row { panel(failure) }
                } else {
                    stage
                }
            }
            // The notice is at the top, and the action that brought it may be further down.
            .onChange(of: shown.isStale) { _, isStale in
                guard isStale else { return }
                scroll.scrollTo(Self.top, anchor: .top)
                AccessibilityNotification.Announcement(PortabilityStrings.staleBackup).post()
            }
        }
        .alert(
            shown.confirmation?.title ?? "",
            isPresented: Binding(get: { shown.confirmation != nil }, set: { if !$0 { shown.confirmation = nil } }),
            presenting: shown.confirmation
        ) { confirmation in
            // The alert clears its binding before this runs, so the confirmation travels with it.
            Button(confirmation.action, role: confirmation.isDestructive ? .destructive : nil) {
                Task { await model.confirmBackupImport(confirmation) }
            }
            Button("Cancel", role: .cancel) {}
        } message: { confirmation in
            Text(confirmation.message)
        }
    }

    @ViewBuilder
    private var stage: some View {
        switch shown.stage {
        case .reading:
            // Another mode's plan: the file and the choice stay, and only the plan is on its way.
            if let last = shown.lastPreview {
                header(last)
                modeChoice(nil)
            }
            row { StatusRow(progress: shown.progress) }
        case .downloading:
            row { StatusRow(progress: shown.progress, text: PortabilityStrings.downloading) }
        case .preview(let preview):
            self.preview(preview)
        case .refused(let problem):
            row { panel(problem) }
        case .failed(let details):
            row {
                ProblemPanel(problem: PortabilityStrings.previewFailed, action: PortabilityStrings.tryAgain, details: details) {
                    model.retryBackupImport()
                }
            }
        case .unavailable(let sentence):
            row { ImportNotice(text: sentence) }
        }
    }

    @ViewBuilder
    private func preview(_ preview: BackupImportPreview) -> some View {
        let plan = preview.plan, totals = plan.totals
        let problem = plan.fileIssue.flatMap(PortabilityStrings.problem)
        if let problem, plan.fileIssue != .noImportableCopies {
            row { fileProblem(problem) }
        } else {
            header(preview)
            // Also over a file with nothing to merge: replacing with an empty backup is allowed.
            modeChoice(PortabilityStrings.accountNote(plan))
            if let problem { row { fileProblem(problem) } }
            Section {
                if let issue = plan.fileIssue, problem == nil {
                    ImportNotice(text: BackupMessages.message(for: issue))
                }
                CountRow(label: "New", count: totals.copiesToCreate)
                CountRow(label: "Updated", count: totals.copiesToUpdate)
                CountRow(label: "Unchanged", count: totals.copiesUnchanged)
                CountRow(label: "Kept", count: totals.copiesKeptNewer, caption: PortabilityStrings.keptCaption)
                CountRow(label: "Skipped", count: totals.copiesSkipped)
                if plan.mode == .replace {
                    CountRow(label: "Will Delete", count: totals.copiesToDelete)
                }
            }
            .listRowBackground(Color.grimoire.surface)
            if problem == nil { action(preview) }
            if !preview.issues.isEmpty {
                Section {
                    ForEach(preview.issues) { issue in
                        IssueText(text: issue.text, isError: issue.isError)
                    }
                }
                .listRowBackground(Color.grimoire.surface)
            }
        }
    }

    private func header(_ preview: BackupImportPreview) -> some View {
        Section {
            if let header = preview.plan.header {
                Text(PortabilityStrings.header(
                    source: header.source, exportedAt: Timestamp.date(from: header.exportedAt), copyCount: header.copyCount))
                    .font(.typeBody)
                    .foregroundStyle(Color.grimoire.text)
            }
            if shown.isStale { ImportNotice(text: PortabilityStrings.staleBackup) }
        }
        .listRowBackground(Color.grimoire.surface)
        .id(Self.top)
    }

    /// The switch, under what the import does to the account the phone follows, if anything. The
    /// note is the section's header, since a row's corners would cut its outline.
    private func modeChoice(_ accountNote: String?) -> some View {
        Section {
            SegmentedChoice(
                label: "Mode", options: [(.merge, PortabilityStrings.merge), (.replace, PortabilityStrings.replace)],
                selection: Binding(
                    get: { shown.mode == .replace ? BackupMode.replace : .merge }, set: { model.setBackupMode($0) }))
                .disabled(model.isImporting)
            Text(shown.mode == .replace ? PortabilityStrings.replaceCaption : PortabilityStrings.mergeCaption)
                .font(.typeSmall)
                .foregroundStyle(Color.grimoire.muted)
        } header: {
            if let accountNote {
                Label {
                    Text(accountNote).foregroundStyle(Color.grimoire.text)
                } icon: {
                    Image(systemName: "person.crop.circle").foregroundStyle(Color.grimoire.info)
                }
                .font(.typeSmall)
                // A surface panel, outlined in blue so that it stands out from the others.
                .padding(Padding.panel)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(Color.grimoire.surface, in: RoundedRectangle(cornerRadius: Radius.lg))
                .overlay(RoundedRectangle(cornerRadius: Radius.lg).strokeBorder(Color.grimoire.info))
                .textCase(nil)
                .padding(.bottom, Spacing.md)
                .listRowInsets(EdgeInsets())
                .accessibilityRemoveTraits(.isHeader)
            }
        }
        .listRowBackground(Color.grimoire.surface)
    }

    private func action(_ preview: BackupImportPreview) -> some View {
        let version = shown.version, isReplace = preview.plan.mode == .replace
        return row {
            FilledButton(title: isReplace ? PortabilityStrings.replaceCollection : PortabilityStrings.importCopies(preview.changes)) {
                Task { await model.importBackup(version) }
            }
            .disabled(model.isImporting || !preview.canImport)
            if model.isImporting {
                StatusRow(progress: shown.progress)
            } else if preview.isComplete, !preview.canImport {
                Text(PortabilityStrings.nothingNew)
                    .font(.typeSmall)
                    .foregroundStyle(Color.grimoire.muted)
                    .frame(maxWidth: .infinity)
                    .multilineTextAlignment(.center)
            }
        }
    }

    // Problems

    private func fileProblem(_ problem: PortabilityStrings.Problem, details: String? = nil) -> some View {
        ProblemPanel(problem: problem, action: PortabilityStrings.chooseAnotherFile, details: details, perform: chooseFile)
    }

    @ViewBuilder
    private func panel(_ problem: ImportFileProblem) -> some View {
        switch problem {
        case .tooLarge:
            if let tooLarge = PortabilityStrings.problem(.fileTooLarge) { fileProblem(tooLarge) }
        case .downloadFailed(let details):
            ProblemPanel(problem: PortabilityStrings.downloadFailed, action: PortabilityStrings.tryAgain, details: details) {
                model.retryBackupImport()
            }
        case .unreadable(let details):
            fileProblem(PortabilityStrings.unreadable, details: details)
        }
    }

    /// Trying again is the filled action once more, so a replace asks again.
    private func panel(_ failure: ImportFailure) -> some View {
        let version = shown.version
        let (problem, details) = switch failure {
        case .safetyBackup(let details): (PortabilityStrings.safetyBackupFailed, details)
        case .write(let details): (PortabilityStrings.writeFailed, details)
        }
        return ProblemPanel(problem: problem, action: PortabilityStrings.tryAgain, details: details) {
            Task { await model.importBackup(version) }
        }
    }

    /// A row that sits on the page, not on a surface.
    private func row(@ViewBuilder _ content: () -> some View) -> some View {
        Section { content() }
            .listRowBackground(Color.clear)
            .listRowSeparator(.hidden)
    }
}
