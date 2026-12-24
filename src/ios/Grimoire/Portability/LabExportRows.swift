// The rows of Import And Export's For The Recognition Lab section (change
// add-ios-collection-portability, Decision 12). Change add-ios-card-scanning adds its own here.
import SwiftUI

struct LabExportRows: View {
    @Environment(AppModel.self) private var appModel
    @Environment(PortabilityModel.self) private var portability

    /// From the tap until the share sheet has closed.
    @Binding var isExporting: Bool
    @State private var exportFailed = false
    @State private var exported: ExportedFile?

    var body: some View {
        if let notice = UsageLogSection.notice(for: appModel) {
            Text(notice)
        } else if let log = appModel.eventLog {
            // As Settings' own row: the share sheet opens only on a written file.
            Button {
                guard !isExporting, !portability.isExporting else { return }
                isExporting = true
                exportFailed = false
                Task {
                    if let file = await UsageLogSection.export(log, model: appModel) {
                        exported = ExportedFile(url: file)
                    } else {
                        exportFailed = true
                        isExporting = false
                    }
                }
            } label: {
                Text(PortabilityStrings.exportUsageLog)
                    .frame(maxWidth: .infinity, minHeight: Size.controlHeight, alignment: .leading)
                    .contentShape(Rectangle())
            }
            .disabled(isExporting)
            .alert(UsageLogSection.exportFailure, isPresented: $exportFailed) {
                Button("OK", role: .cancel) {}
            }
            .sheet(item: $exported, onDismiss: { isExporting = false }) { file in
                ShareSheet(url: file.url) { exported = nil }
                    .ignoresSafeArea()
            }
        }
    }
}
