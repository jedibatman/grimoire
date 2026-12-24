// The Import ManaBox CSV sheet (design, Global Constraints, "Screens"): the counts, the filled
// action, and the file's rows with their issues, all of them or only the skipped rows or those
// with warnings.
import GrimoirePortability
import SwiftUI

struct ManaBoxImportView: View {
    let model: PortabilityModel

    @State private var choosingFile = false

    var body: some View {
        Group {
            if let shown = model.manaBoxImport {
                ManaBoxImportContent(model: model, shown: shown) { choosingFile = true }
                    .id(shown.id)
            } else {
                Color.clear                                  // the sheet is on its way out
            }
        }
        .importSheet(title: PortabilityStrings.importManaBox, model: model) { model.cancelManaBoxImport() }
        .fileImporter(isPresented: $choosingFile, allowedContentTypes: ImportFileKind.manaBoxCSV.contentTypes) { model.chooseManaBox($0) }
    }
}

private struct ManaBoxImportContent: View {
    private static let top = "top"

    let model: PortabilityModel
    let shown: PortabilityModel.ManaBoxImport
    let chooseFile: () -> Void

    @State private var filter = ManaBoxImportPreview.Filter.all

    var body: some View {
        ScrollViewReader { scroll in
            List {
                if case .write(let details) = shown.failure {
                    row { failurePanel(details) }
                } else {
                    stage
                }
            }
            // The notice is at the top, and the action that brought it may be further down.
            .onChange(of: shown.isStale) { _, isStale in
                guard isStale else { return }
                scroll.scrollTo(Self.top, anchor: .top)
                AccessibilityNotification.Announcement(PortabilityStrings.staleManaBox).post()
            }
        }
    }

    @ViewBuilder
    private var stage: some View {
        switch shown.stage {
        case .reading:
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
                    model.retryManaBoxImport()
                }
            }
        case .unavailable(let sentence):
            row { ImportNotice(text: sentence) }
        }
    }

    @ViewBuilder
    private func preview(_ preview: ManaBoxImportPreview) -> some View {
        let totals = preview.preview.totals
        if let problem = preview.fileProblem {
            row { fileProblem(problem) }
        }
        // A file whose rows were read shows them even when it is refused: they say why.
        if preview.fileIssue == nil || !preview.preview.rows.isEmpty {
            Section {
                if shown.isStale { ImportNotice(text: PortabilityStrings.staleManaBox) }
                CountRow(label: "Rows Read", count: totals.rowsRead)
                CountRow(label: "Rows To Import", count: totals.importableRows)
                CountRow(label: "Rows Skipped", count: totals.skippedRows)
                CountRow(label: "Copies To Add", count: totals.copiesToAdd)
                CountRow(label: "Groups", count: totals.groups)
            }
            .listRowBackground(Color.grimoire.surface)
            .id(Self.top)
            action(preview)
            Section {
                SegmentedChoice(
                    label: "Rows", options: ManaBoxImportPreview.Filter.allCases.map { ($0, $0.rawValue) }, selection: $filter)
                ForEach(preview.rows(filter)) { ManaBoxRowView(row: $0) }
            }
            .listRowBackground(Color.grimoire.surface)
        }
    }

    private func action(_ preview: ManaBoxImportPreview) -> some View {
        let version = shown.version
        return row {
            FilledButton(title: PortabilityStrings.importCopies(preview.preview.totals.copiesToAdd)) {
                Task { await model.importManaBox(version) }
            }
            .disabled(model.isImporting || !preview.canImport)
            if model.isImporting { StatusRow(progress: shown.progress) }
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
            fileProblem(PortabilityStrings.manaBoxProblem(
                ManaBoxImporter.messages[ManaBoxFileIssue.fileTooLarge.rawValue] ?? ""))
        case .downloadFailed(let details):
            ProblemPanel(problem: PortabilityStrings.downloadFailed, action: PortabilityStrings.tryAgain, details: details) {
                model.retryManaBoxImport()
            }
        case .unreadable(let details):
            fileProblem(PortabilityStrings.unreadable, details: details)
        }
    }

    private func failurePanel(_ details: String) -> some View {
        let version = shown.version
        return ProblemPanel(problem: PortabilityStrings.writeFailed, action: PortabilityStrings.tryAgain, details: details) {
            Task { await model.importManaBox(version) }
        }
    }

    /// A row that sits on the page, not on a surface.
    private func row(@ViewBuilder _ content: () -> some View) -> some View {
        Section { content() }
            .listRowBackground(Color.clear)
            .listRowSeparator(.hidden)
    }
}

/// One row of the file, with its issues under it.
private struct ManaBoxRowView: View {
    let row: ManaBoxImportPreview.Row

    var body: some View {
        VStack(alignment: .leading, spacing: Spacing.xxs) {
            Text(row.title)
                .font(.typeBody)
                .foregroundStyle(row.isSkipped ? Color.grimoire.muted : Color.grimoire.text)
                .lineLimit(row.isSkipped ? 3 : nil)          // the name is the file's own
            ForEach(row.issues) { IssueText(text: $0.text, isError: $0.isError) }
        }
        .accessibilityElement(children: .combine)
    }
}
