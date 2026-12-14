// The Usage Log section of Settings (design, Decision 9 and Global Constraints, "App
// Strings"): the event count, Export Usage Log, and Clear Usage Log. Every event goes
// through AppModel.record(_:).
import GrimoireEvents
import SwiftUI
import UIKit

struct UsageLogSection: View {
    @Environment(AppModel.self) private var appModel
    @State private var count: Int?
    @State private var confirmingClear = false
    @State private var exporting = false
    @State private var exportFailed = false
    @State private var exported: ExportedFile?

    static let unavailable = "The usage log could not be opened. Grimoire keeps working without it."
    static let footer =
        "Grimoire records what you do in the app on this iPhone, never card names, searches, or notes. Nothing leaves the phone unless you export it."
    static let exportFailure = "The usage log could not be exported."

    /// The sentence shown in place of the log's rows, when it could not be opened.
    static func notice(for model: AppModel) -> String? {
        model.usageLogAvailable ? nil : unavailable
    }

    var body: some View {
        Section {
            if let notice = Self.notice(for: appModel) {
                Text(notice)
            } else if let log = appModel.eventLog {
                LabeledContent("Events", value: count?.formatted() ?? "")
                    // One element whose value is the count, so a UI test can read it.
                    .accessibilityElement(children: .ignore)
                    .accessibilityLabel("Events")
                    .accessibilityValue(count?.formatted() ?? "")
                    .accessibilityIdentifier("usage-log-count")
                    .task(id: appModel.usageLogRevision) {
                        // Awaiting flush() first makes the count include every event recorded
                        // before this reload.
                        await log.flush()
                        count = try? await log.count()
                    }
                    .alert("Clear Usage Log?", isPresented: $confirmingClear) {
                        Button("Clear Usage Log", role: .destructive) {
                            Task { await Self.clear(log, model: appModel) }
                        }
                        Button("Cancel", role: .cancel) {}
                    } message: {
                        Text(Self.clearMessage(count ?? 0))
                    }

                // The file is written first; the share sheet opens only on a written file, and
                // a failed write shows its message instead.
                Button("Export Usage Log") {
                    exporting = true
                    exportFailed = false
                    Task {
                        if let file = await Self.export(log, model: appModel) {
                            exported = ExportedFile(url: file)
                        } else {
                            exportFailed = true
                        }
                        exporting = false
                    }
                }
                .disabled(exporting || exported != nil)
                .alert(Self.exportFailure, isPresented: $exportFailed) {
                    Button("OK", role: .cancel) {}
                }
                .sheet(item: $exported) { file in
                    ShareSheet(url: file.url) { exported = nil }
                        .ignoresSafeArea()
                }

                Button("Clear Usage Log", role: .destructive) {
                    confirmingClear = true
                }
                .disabled(count == nil)                      // the confirmation states the count
            }
        } header: {
            Text("Usage Log").textCase(nil)
        } footer: {
            Text(Self.footer)
        }
    }

    /// "This deletes <N> events from this iPhone.", with "event" for one.
    static func clearMessage(_ count: Int) -> String {
        count == 1 ? "This deletes 1 event from this iPhone." : "This deletes \(count.formatted()) events from this iPhone."
    }

    /// Removes earlier export files, writes the export to the model's export directory, and
    /// records `export_done` once the file is written. Nil, with nothing recorded, when the
    /// write fails.
    static func export(_ log: EventLog, model: AppModel) async -> URL? {
        UsageLogExports.removeEarlier(in: model.exportDirectory)
        guard let export = try? await log.export(to: model.exportDirectory) else { return nil }
        model.record(ExportDone(kind: .usageEvents, itemCount: export.eventCount))
        return export.fileURL
    }

    /// Clears the log, records `usage_log_cleared` with the number removed, and removes the
    /// export files. A clear that fails records nothing; the count still shows what is stored.
    static func clear(_ log: EventLog, model: AppModel) async {
        guard let removed = try? await log.clear() else { return }
        model.record(UsageLogCleared(removedCount: removed))
        UsageLogExports.removeEarlier(in: model.exportDirectory)
    }
}

/// The export files Export Usage Log leaves in its directory.
enum UsageLogExports {
    /// Deletes every `grimoire-usage-events-*.jsonl` file in `directory`, and nothing else. A
    /// directory that cannot be read, or a file that cannot be removed, is left as it is.
    static func removeEarlier(in directory: URL) {
        let names = (try? FileManager.default.contentsOfDirectory(atPath: directory.path)) ?? []
        for name in names where name.hasPrefix("grimoire-usage-events-") && name.hasSuffix(".jsonl") {
            try? FileManager.default.removeItem(at: directory.appending(path: name))
        }
    }
}

/// A written export, for the share sheet.
struct ExportedFile: Identifiable {
    let url: URL
    var id: URL { url }
}

/// The system share sheet offering one file; `finished` runs when the reader shares or
/// cancels.
struct ShareSheet: UIViewControllerRepresentable {
    let url: URL
    let finished: () -> Void

    func makeUIViewController(context: Context) -> UIActivityViewController {
        let controller = UIActivityViewController(activityItems: [url], applicationActivities: nil)
        controller.completionWithItemsHandler = { _, _, _, _ in finished() }
        return controller
    }

    func updateUIViewController(_ controller: UIActivityViewController, context: Context) {}
}
