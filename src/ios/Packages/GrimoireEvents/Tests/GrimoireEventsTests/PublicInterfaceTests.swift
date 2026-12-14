// The interface the app target uses, through a plain import: the events' initializers, the
// log's in-memory open, recording, and reading back.
import GrimoireEvents
import Testing

struct PublicInterfaceTests {
    @Test func theAppCanBuildAndRecordEachEvent() async throws {
        let log = try EventLog.inMemory(appVersion: "0.1.0 (1)")
        log.record(AppOpened(coldStart: true, newSession: true))
        log.record(TabSelected(tab: .settings))
        log.record(ExportDone(kind: .usageEvents, itemCount: 2))
        log.record(UsageLogCleared(removedCount: 2))
        log.record(CatalogUpdated(printCount: 120_276, unresolvedCopies: 0, firstInstall: true))
        await log.flush()
        #expect(await log.writeFailures == 0)
        let names = try await log.events(limit: 10).map(\.name)
        #expect(names == ["catalog_updated", "usage_log_cleared", "export_done", "tab_selected", "app_opened"])
        #expect(EventLogCap.standard.maxEvents == 50_000)
        #expect(EventLogCap.standard.keepAfterTrim == 45_000)
    }
}
