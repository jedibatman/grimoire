// The Import Backup sheet (design, "Screens"). So far it shows only that a file is being read,
// its problem, or its counts; task 10.2 builds the rest, the import included.
import GrimoirePortability
import SwiftUI

struct BackupImportView: View {
    let model: PortabilityModel

    var body: some View {
        NavigationStack {
            Group {
                switch model.backupImport?.stage {
                case .reading, nil:
                    ProgressView()
                case .downloading:
                    ProgressView("Downloading the file…")
                case .preview(let preview, _):
                    if let issue = preview.plan.fileIssue {
                        problem(BackupMessages.message(for: issue))
                    } else {
                        counts(preview.plan.totals)
                    }
                case .refused(.tooLarge):
                    problem(BackupMessages.message(for: .fileTooLarge))
                case .refused(.downloadFailed):
                    problem("This File Couldn't Be Downloaded")
                case .refused(.unreadable):
                    problem("This File Couldn't Be Opened")
                case .failed:
                    problem("Couldn't Prepare the Preview")
                case .unavailable(let sentence):
                    problem(sentence)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(Color.grimoire.bg)
            .navigationTitle("Import Backup")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Cancel") { model.closeBackupImport() }
                }
            }
        }
    }

    private func problem(_ sentence: String) -> some View {
        Text(sentence)
            .font(.typeBody)
            .foregroundStyle(Color.grimoire.muted)
            .multilineTextAlignment(.center)
            .padding(Padding.page)
    }

    private func counts(_ totals: BackupTotals) -> some View {
        List {
            LabeledContent("New", value: totals.copiesToCreate.formatted())
            LabeledContent("Updated", value: totals.copiesToUpdate.formatted())
            LabeledContent("Unchanged", value: totals.copiesUnchanged.formatted())
            LabeledContent("Kept", value: totals.copiesKeptNewer.formatted())
            LabeledContent("Skipped", value: totals.copiesSkipped.formatted())
        }
    }
}
