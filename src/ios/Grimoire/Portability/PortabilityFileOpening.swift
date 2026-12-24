// Backups opened from Files, AirDrop, or the share sheet (design, Decision 11): each opens the
// Import Backup sheet over whatever is showing, and imports nothing.
import SwiftUI
import UIKit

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
            .onChange(of: model.backupImport != nil, initial: true) { _, isOpen in
                if isOpen { BackupImportWindow.show(model) }
            }
    }
}

/// The window that holds the Import Backup sheet. A sheet of the app's own window would make
/// SwiftUI dismiss any sheet, cover, or alert already open there, and with it what was typed.
/// Above that window, the sheet leaves everything under it as it was.
final class BackupImportWindow: UIWindow {
    /// The one on screen, and the window that was key before it.
    private static var current: BackupImportWindow?
    private weak var previousKeyWindow: UIWindow?
    private let model: PortabilityModel

    private init(_ scene: UIWindowScene, _ model: PortabilityModel) {
        self.model = model
        super.init(windowScene: scene)
        windowLevel = .normal + 1
        accessibilityViewIsModal = true
        previousKeyWindow = scene.keyWindow
        // The sheet gets no environment from the app's own views: pass what it needs.
        // It closes in a turn of its own: SwiftUI is still inside its update when it reports the
        // sheet gone, and another key window can move the keyboard, which enters that update again
        // and ends the app.
        let presenter = BackupImportPresenter(
            model: model, leavingSheet: { [weak self] in self?.leavingSheet },
            onClose: { [weak self] in Task { self?.sheetClosed() } })
        let host = UIHostingController(rootView: presenter)
        host.view.backgroundColor = .clear
        rootViewController = host
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("Not used") }

    /// Shows the import of `model` in one window: a second file takes the first one's place in its
    /// sheet, and one opened while that sheet is closing gets the next window.
    static func show(_ model: PortabilityModel) {
        guard current?.model !== model || current?.windowScene == nil else { return }
        guard let scene = UIApplication.shared.connectedScenes.compactMap({ $0 as? UIWindowScene }).first else { return }
        let window = BackupImportWindow(scene, model)
        current = window
        window.makeKeyAndVisible()
    }

    private var leavingSheet: UIViewController? {
        guard let sheet = rootViewController?.presentedViewController, sheet.isBeingDismissed else { return nil }
        return sheet
    }

    private func sheetClosed() {
        isHidden = true
        previousKeyWindow?.makeKey()
        if Self.current === self { Self.current = nil }
        model.backupImportClosed()
        if model.backupImport != nil { Self.show(model) }
    }
}

private struct BackupImportPresenter: View {
    let model: PortabilityModel
    /// The sheet while it is on its way out, or being dragged.
    let leavingSheet: () -> UIViewController?
    let onClose: () -> Void
    /// Never true again once false: SwiftUI can lose a sheet that is asked back while it closes,
    /// which would leave an empty window over the app.
    @State private var isOpen = true
    /// The import that the sheet was showing when it was last not on its way out.
    @State private var shown: PortabilityModel.BackupImport?

    var body: some View {
        Color.clear
            .onChange(of: model.backupImport?.id, initial: true) {
                if model.backupImport == nil { isOpen = false }
                guard let sheet = leavingSheet() else {
                    shown = model.backupImport
                    return
                }
                // Nil when nothing animates. A swipe that the reader takes back leaves the sheet
                // open, now with the new file.
                sheet.transitionCoordinator?.animate(alongsideTransition: nil) { transition in
                    if transition.isCancelled { shown = model.backupImport }
                }
            }
            .sheet(isPresented: Binding(get: { isOpen }, set: { if !$0 { swipedAway() } }), onDismiss: onClose) {
                BackupImportView(model: model)
            }
    }

    /// SwiftUI also calls this at the end of a close that the model began, when the model may
    /// already hold the next file: `isOpen` is false by then. A file that arrived while the reader
    /// swiped the sheet away was not swiped away itself: it gets the next window.
    private func swipedAway() {
        guard isOpen else { return }
        isOpen = false
        if model.backupImport === shown { model.cancelBackupImport() } else { shown?.cancel() }
    }
}
