// Backups opened from Files, AirDrop, or the share sheet (design, Decision 11): each opens the
// Import Backup sheet over whatever tab is showing, and imports nothing.
import SwiftUI

extension View {
    /// Gives the views inside the app's PortabilityModel, removes the last run's export at
    /// launch, and shows the preview of a backup that is opened with Grimoire. It reads the
    /// AppModel from the environment.
    func portabilityFileOpening() -> some View { modifier(PortabilityFileOpening()) }
}

private struct PortabilityFileOpening: ViewModifier {
    @Environment(AppModel.self) private var appModel

    func body(content: Content) -> some View {
        let model = PortabilityModel.of(appModel)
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
