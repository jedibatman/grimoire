// The Usage Log section's export and clear (design, Decision 9 and Global Constraints, "App
// Strings"): an export is written before the share sheet is offered, and recorded only once
// written; a failed export offers nothing; Clear records how many events it removed; and
// earlier export files are removed before each export and on Clear.
import Foundation
import GrimoireEvents
import Testing

@testable import Grimoire

@MainActor
struct UsageLogSectionTests {
    private static func model(_ log: EventLog, exportDirectory: URL) -> AppModel {
        AppModel(
            catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { log },
            exportDirectory: exportDirectory)
    }

    private static func exportNames(in folder: ScratchFolder) throws -> [String] {
        try FileManager.default.contentsOfDirectory(atPath: folder.url.path).sorted()
    }

    @Test func exportWritesTheFileThenRecordsExportDoneWithItsCount() async throws {
        let folder = try ScratchFolder()
        let log = try Fixture.eventLog()
        let model = Self.model(log, exportDirectory: folder.url)
        model.record(TabSelected(tab: .search))
        model.record(TabSelected(tab: .scan))

        let file = try #require(await UsageLogSection.export(log, model: model))
        #expect(file.deletingLastPathComponent().standardizedFileURL == folder.url.standardizedFileURL)
        let lines = try String(contentsOf: file, encoding: .utf8).split(separator: "\n")
        #expect(lines.count == 3)                            // the header and the two events

        let events = try await Fixture.events(log)
        #expect(events.map(\.name) == ["tab_selected", "tab_selected", "export_done"])
        let payload = try Fixture.payload(try #require(events.last))
        #expect(payload["kind"] as? String == "usage_events")
        #expect(payload["item_count"] as? Int == 2)
    }

    @Test func aFailedExportOffersNoFileAndRecordsNothing() async throws {
        let folder = try ScratchFolder()
        let plainFile = folder.url.appending(path: "not-a-folder")
        try Data("x".utf8).write(to: plainFile)
        let log = try Fixture.eventLog()
        let model = Self.model(log, exportDirectory: plainFile)
        model.record(TabSelected(tab: .search))

        #expect(await UsageLogSection.export(log, model: model) == nil)
        #expect(try await Fixture.events(log).map(\.name) == ["tab_selected"])
    }

    @Test func theExportFailureMessageIsTheDesignsString() {
        #expect(UsageLogSection.exportFailure == "The usage log could not be exported.")
    }

    @Test func exportRemovesEarlierExportFilesAndNothingElse() async throws {
        let folder = try ScratchFolder()
        for name in ["grimoire-usage-events-20261201T000000Z.jsonl", "grimoire-usage-events-20261202T000000Z.jsonl", "other.jsonl"] {
            try Data("x".utf8).write(to: folder.url.appending(path: name))
        }
        let log = try Fixture.eventLog()
        let model = Self.model(log, exportDirectory: folder.url)

        let file = try #require(await UsageLogSection.export(log, model: model))
        #expect(try Self.exportNames(in: folder) == [file.lastPathComponent, "other.jsonl"].sorted())
    }

    @Test func confirmedClearRecordsTheRemovedCountAndRemovesExportFiles() async throws {
        let folder = try ScratchFolder()
        let log = try Fixture.eventLog()
        let model = Self.model(log, exportDirectory: folder.url)
        model.record(TabSelected(tab: .search))
        model.record(TabSelected(tab: .scan))
        _ = try #require(await UsageLogSection.export(log, model: model))   // a third event, export_done
        try Data("x".utf8).write(to: folder.url.appending(path: "other.jsonl"))

        await UsageLogSection.clear(log, model: model)

        let events = try await Fixture.events(log)
        #expect(events.map(\.name) == ["usage_log_cleared"])
        #expect(try Fixture.payload(try #require(events.first))["removed_count"] as? Int == 3)
        #expect(try await log.count() == 1)
        #expect(try Self.exportNames(in: folder) == ["other.jsonl"])
    }

    @Test(arguments: [(0, "This deletes 0 events from this iPhone."), (1, "This deletes 1 event from this iPhone."),
                      (3, "This deletes 3 events from this iPhone."), (1_234, "This deletes 1,234 events from this iPhone.")])
    func theClearConfirmationStatesTheCount(_ count: Int, _ message: String) {
        #expect(UsageLogSection.clearMessage(count) == message)
    }
}
