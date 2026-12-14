// The Usage Log section of Settings (design, Decision 9 and Global Constraints, "App
// Strings"): the event count, Export Usage Log, and Clear Usage Log. Every event goes
// through AppModel.record(_:).
import GrimoireEvents
import SwiftUI
import UniformTypeIdentifiers

struct UsageLogSection: View {
    @Environment(AppModel.self) private var appModel
    @State private var count: Int?
    @State private var confirmingClear = false
    @State private var exportFailed = false

    static let unavailable = "The usage log could not be opened. Grimoire keeps working without it."
    static let footer =
        "Grimoire records what you do in the app on this iPhone, never card names, searches, or notes. Nothing leaves the phone unless you export it."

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
                            Task { await clear(log) }
                        }
                        Button("Cancel", role: .cancel) {}
                    } message: {
                        Text(Self.clearMessage(count ?? 0))
                    }
                    .alert("The usage log could not be exported.", isPresented: $exportFailed) {}

                ShareLink(item: UsageLogFile(log: log, finished: exportFinished), preview: SharePreview("Usage Log")) {
                    Text("Export Usage Log")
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

    private func clear(_ log: EventLog) async {
        // A clear that fails records nothing; the count still shows what is stored.
        guard let removed = try? await log.clear() else { return }
        appModel.record(UsageLogCleared(removedCount: removed))
    }

    private func exportFinished(_ export: EventExport?) {
        if let export {
            appModel.record(ExportDone(kind: .usageEvents, itemCount: export.eventCount))
        } else {
            exportFailed = true
        }
    }
}

/// The usage log as a file for ShareLink. The file is written when the share sheet asks for
/// it, at most once per share, then offered; `finished` hears of each write or failure.
struct UsageLogFile: Transferable {
    let log: EventLog
    let finished: @MainActor (EventExport?) -> Void
    private let written = WrittenOnce()

    init(log: EventLog, finished: @escaping @MainActor (EventExport?) -> Void) {
        self.log = log
        self.finished = finished
    }

    static let contentType = UTType(filenameExtension: "jsonl", conformingTo: .utf8PlainText) ?? .utf8PlainText

    static var transferRepresentation: some TransferRepresentation {
        FileRepresentation(exportedContentType: contentType) { file in
            SentTransferredFile(try await file.written.export(file.log, finished: file.finished).fileURL)
        }
    }

    /// Writes the export once and hands every later request the same file.
    actor WrittenOnce {
        private var export: Task<EventExport, any Error>?

        func export(_ log: EventLog, finished: @escaping @MainActor (EventExport?) -> Void) async throws -> EventExport {
            if let export { return try await export.value }
            let task = Task {
                do {
                    let written = try await log.export(to: FileManager.default.temporaryDirectory)
                    await finished(written)
                    return written
                } catch {
                    await finished(nil)
                    throw error
                }
            }
            export = task
            return try await task.value
        }
    }
}
