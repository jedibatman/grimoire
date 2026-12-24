// The Import And Export screen (design, Decision 12 and Global Constraints, "Screens"): every file
// action of the app, in three sections. A chosen backup opens in the Import Backup sheet, which
// has a window of its own (PortabilityFileOpening); a ManaBox file opens in a sheet of this screen.
import GrimoirePortability
import SwiftUI

struct ImportExportView: View {
    @Environment(PortabilityModel.self) private var model

    @State private var choosingBackup = false
    @State private var choosingManaBox = false
    @State private var showingManaBox = false
    @State private var offer = ExportOffer()

    var body: some View {
        List {
            backupSection
            manaBoxSection
            Section {
                LabExportRows(isExporting: $offer.isExportingLog)
                    .disabled(model.isExporting)             // its share sheet would keep the file exporter away
            } header: {
                Text(PortabilityStrings.labSection).textCase(nil)
            } footer: {
                Text(PortabilityStrings.labFooter)
            }
            .listRowBackground(Color.grimoire.surface)
        }
        .scrollContentBackground(.hidden)
        .background(Color.grimoire.bg)
        .navigationTitle(PortabilityStrings.title)
        .navigationBarTitleDisplayMode(.inline)              // a large one is cut at the largest text sizes
        .sheet(isPresented: $showingManaBox, onDismiss: manaBoxSheetClosed) { ManaBoxImportView(model: model) }
        .onChange(of: model.manaBoxImport == nil) { _, isClosed in
            if isClosed { showingManaBox = false }
        }
    }

    private var cannotExport: Bool { model.portability == nil || model.isExporting || offer.isExportingLog }

    private var backupSection: some View {
        Section {
            TaskButton(title: PortabilityStrings.exportBackup, isRunning: model.isExporting) {
                Task { await offer.export(from: model) }
            }
            .disabled(cannotExport)
            .fileExporter(
                isPresented: Binding(get: { offer.shown != nil }, set: { if !$0 { offer.closed() } }),
                item: offer.shown.map { BackupFile(url: $0.fileURL) }, contentTypes: [.grimoireBackup],
                defaultFilename: offer.shown?.fileURL.lastPathComponent
            ) { model.exporterClosed($0) } onCancellation: { model.exporterClosed(nil) }
            if let details = model.exportFailure {
                ProblemPanel(problem: PortabilityStrings.exportFailed, action: PortabilityStrings.tryAgain, details: details) {
                    Task { await offer.export(from: model) }
                }
                .disabled(cannotExport)
            }
            TaskButton(title: PortabilityStrings.importBackup, isRunning: model.backupImport?.isAtWork(model) == true) {
                choosingBackup = true
            }
            .disabled(!model.canImport || offer.isExportingLog)
            .fileImporter(isPresented: $choosingBackup, allowedContentTypes: ImportFileKind.backup.contentTypes) { model.chooseBackup($0) }
            if let export = model.export { ShareBackupRow(export: export).disabled(offer.isExportingLog) }
        } header: {
            Text(PortabilityStrings.backupSection).textCase(nil)
        } footer: {
            SectionFooter(
                text: model.importUnavailable ?? PortabilityStrings.backupFooter,
                statuses: [model.exportProgress, model.backupImport?.progress])
        }
        .listRowBackground(Color.grimoire.surface)
    }

    private var manaBoxSection: some View {
        Section {
            TaskButton(title: PortabilityStrings.importManaBox, isRunning: model.manaBoxImport?.isAtWork(model) == true) {
                choosingManaBox = true
            }
            .disabled(!model.canImport || offer.isExportingLog)
            .fileImporter(isPresented: $choosingManaBox, allowedContentTypes: ImportFileKind.manaBoxCSV.contentTypes) { result in
                model.chooseManaBox(result)
                showingManaBox = model.manaBoxImport != nil
            }
        } header: {
            Text(PortabilityStrings.manaBoxSection).textCase(nil)
        } footer: {
            SectionFooter(text: PortabilityStrings.manaBoxFooter, statuses: [model.manaBoxImport?.progress])
        }
        .listRowBackground(Color.grimoire.surface)
    }

    /// Also after the reader swiped the sheet away.
    private func manaBoxSheetClosed() {
        model.cancelManaBoxImport()
        // Still there only while it is being saved: its result needs the sheet.
        showingManaBox = model.manaBoxImport != nil
        model.manaBoxImportClosed()
    }
}

/// A row that starts a task. It keeps its label while the task runs, beside a spinner.
private struct TaskButton: View {
    let title: String
    let isRunning: Bool
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            HStack {
                Text(title)
                Spacer(minLength: 0)
                if isRunning { ProgressView() }
            }
            .frame(minHeight: Size.controlHeight)
            .contentShape(Rectangle())
        }
    }
}

/// A section's sentence, under the status lines of the tasks that run in it.
private struct SectionFooter: View {
    let text: String
    let statuses: [ProgressStatus?]

    var body: some View {
        VStack(alignment: .leading, spacing: Spacing.xxs) {
            ForEach(Array(statuses.enumerated()), id: \.offset) { _, status in
                if let line = status?.text { Text(line).monospacedDigit() }
            }
            Text(text)
        }
    }
}

/// The written backup, for AirDrop and the other apps of the share sheet.
private struct ShareBackupRow: View {
    let export: BackupExport

    var body: some View {
        let name = export.fileURL.lastPathComponent
        ShareLink(item: BackupFile(url: export.fileURL), preview: SharePreview(name)) {
            VStack(alignment: .leading, spacing: Spacing.hair) {
                Text(PortabilityStrings.shareBackup)
                Text(name)
                    .font(.typeCaption)
                    .foregroundStyle(Color.grimoire.muted)
            }
            .frame(maxWidth: .infinity, minHeight: Size.controlHeight, alignment: .leading)
            .contentShape(Rectangle())
        }
    }
}

extension FileImport {
    /// Whether the file is being read or planned, or its import saved.
    func isAtWork(_ model: PortabilityModel) -> Bool {
        switch stage {
        case .reading, .downloading: true
        case .preview: model.isImporting
        case .refused, .failed, .unavailable: false
        }
    }
}
