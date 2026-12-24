// Backups opened from Files, AirDrop, or the share sheet (design, Decision 11): each opens the
// Import Backup sheet over whatever tab is showing, and imports nothing.
import SwiftUI

extension View {
    /// Gives the views inside `model`, the app's one, removes the last run's export at launch,
    /// and shows the preview of a backup that is opened with Grimoire.
    func portabilityFileOpening(_ model: PortabilityModel) -> some View { modifier(PortabilityFileOpening(model: model)) }
}

private struct PortabilityFileOpening: ViewModifier {
    let model: PortabilityModel

    func body(content: Content) -> some View {
        content
            .environment(model)
            .onAppear { model.launch() }
            .onOpenURL { model.openFile($0) }
            .sheet(isPresented: Binding(
                get: { model.backupImport != nil }, set: { if !$0 { model.closeBackupImport() } })
            ) {
                BackupImportView(model: model)
            }
    }
}
