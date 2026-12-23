// Times the largest exports and imports, and an apply's memory, against the design's Performance
// Budgets. Runs only with GRIMOIRE_IOS_SCALE=1 (TEST_RUNNER_GRIMOIRE_IOS_SCALE=1 pnpm ios:test).
import Foundation
import GRDB
import GrimoireData
import Synchronization
import Testing
@testable import GrimoirePortability

@Suite(.serialized, .enabled(if: ProcessInfo.processInfo.environment["GRIMOIRE_IOS_SCALE"] == "1"))
struct PortabilityScaleTests {
    private static let megabyte = 1_048_576.0

    /// Runs `body` and prints what it took; it must stay within `budget`, when the design has one.
    private static func timed<Value>(_ name: String, budget seconds: Double?, _ body: () async throws -> Value) async throws -> Value {
        let start = ContinuousClock.now
        let value = try await body()
        let took = (ContinuousClock.now - start) / .seconds(1)
        print("SCALE \(name): \(String(format: "%.2f", took)) s of \(seconds.map { "\($0) s" } ?? "no budget")")
        if let seconds { #expect(took <= seconds, "\(name)") }
        return value
    }

    /// 20,000 prints of 10,000 cards in 200 sets.
    private static func prints() throws -> [PrintFacts] {
        try (0..<20_000).map { number in
            let card = number / 2
            return PrintFacts(
                id: try #require(CopyID.parse(BackupText.id(1_000_000 + number))),
                oracleID: try #require(CopyID.parse(BackupText.id(2_000_000 + card))), name: "Æther Card Number \(card)",
                oracleName: "Æther Card Number \(card)", faceNames: [], setCode: "S\(number % 200)", collectorNumber: "\(number / 200)",
                finishes: [.nonfoil, .foil])
        }
    }

    private static func copies(_ numbers: Range<Int>, of prints: [PrintFacts], notes: String, minutes: Int = 0) -> [Copy] {
        numbers.map { number in
            let print = prints[number % prints.count]
            var copy = TestPhone.copy(number, name: print.name, print: print.id, notes: number.isMultiple(of: 3) ? notes : nil, minutes: minutes)
            copy.setCode = print.setCode
            copy.collectorNumber = print.collectorNumber
            // Ids spread as random ones are, so rows land all over the table.
            var id = copy.id.uuid
            id.0 = UInt8(truncatingIfNeeded: number &* 167)
            id.1 = UInt8(truncatingIfNeeded: number &* 59)
            copy.id = UUID(uuid: id)
            return copy
        }
    }

    @Test func oneHundredThousandCopies() async throws {
        try await TemporaryFolder.use { folder in
            let idle = MemoryFootprint.now
            let file = folder.appending(path: "file.grimoirebackup")
            let phone: TestPhone
            do {
                let prints = try Self.prints()
                let user = try UserDatabase(url: folder.appending(path: "user.sqlite"))
                let store = try TemporaryCatalog(prints, in: folder).store
                phone = try TestPhone(folder, catalog: EffectivePrintCatalog(EffectiveCatalog(catalog: store, user: user)))
                try phone.store(Self.copies(0..<100_000, of: prints, notes: "In the binder on the shelf"), following: TestPhone.marker)
                // Half the stored copies change, half go, and as many are new.
                try TestPhone.file(
                    Self.copies(50_000..<150_000, of: prints, notes: "In the box — under the desk", minutes: 5), account: TestPhone.otherMarker
                ).write(to: file)
            }

            let export = try await Self.timed("Export 100,000 copies", budget: 10) { try await phone.service.exportBackup(progress: nil) }
            #expect(export.copyCount == 100_000)
            let data = try Data(contentsOf: file)
            do {
                let merge = try await Self.timed("Preview a 100,000-copy merge", budget: 15) { try await phone.preview(data, .merge) }
                // Another account's file: every copy is new.
                #expect(merge.plan.totals.copiesToCreate == 100_000)
            }
            let preview = try await Self.timed("Preview a 100,000-copy replace", budget: 15) { try await phone.preview(data, .replace) }
            #expect(preview.plan.totals.counts[..<3] == [50_000, 50_000, 50_000])

            let held = MemoryFootprint.now
            let peak = MemoryFootprint.Peak()
            let outcome = try await Self.timed("Apply a 100,000-copy replace", budget: 60) {
                try await phone.service.applyBackup(data, preview: preview, progress: nil)
            }
            let highest = peak.stop()
            func shown(_ bytes: Int) -> String { String(format: "%.0f MB", Double(bytes) / Self.megabyte) }
            print("SCALE Memory: \(shown(idle)) idle, \(shown(held)) before the apply, \(shown(highest)) at its peak (\(data.count) byte file)")
            #expect(Double(highest - idle) / Self.megabyte <= 600)
            guard case .applied = outcome else {
                Issue.record("The replace was not applied")
                return
            }
            #expect(try await phone.user.writer.read { try StoredCopies.count($0) } == 100_000)
        }
    }

    @Test func tenThousandManaBoxRows() async throws {
        try await TemporaryFolder.use { folder in
            let prints = try Self.prints()
            let store = try TemporaryCatalog(prints, in: folder).store
            let phone = try TestPhone(folder, store: store)
            let before = Self.copies(0..<25_000, of: prints, notes: "In the binder on the shelf")
            try phone.store(before, following: TestPhone.marker)
            // Half the rows resolve by id, half by set code and collector number. They add 25,000 copies, the most a file may.
            let rows = (0..<10_000).map { number in
                let print = prints[number * 2]
                let id = number.isMultiple(of: 2) ? CopyID.text(print.id) : ""
                return "\(print.name),\(print.setCode),\(print.collectorNumber),foil,\(number % 4 < 2 ? 2 : 3),\(id)\n"
            }
            let data = Data(("Name,Set code,Collector number,Foil,Quantity,Scryfall ID\n" + rows.joined()).utf8)
            let preview = try await Self.timed("Preview a 10,000-row ManaBox CSV", budget: 5) {
                try await phone.service.previewManaBox(data)
            }
            #expect(preview.totals.importableRows == 10_000)
            let outcome = try await Self.timed("Apply a 10,000-row ManaBox CSV of 25,000 copies", budget: nil) {
                try await phone.service.applyManaBox(data, preview: preview)
            }
            #expect(outcome == .applied(ManaBoxApplied(copiesAdded: 25_000, groupsTouched: 10_000, rowsSkipped: 0)))
            #expect(try await phone.user.writer.read { try StoredCopies.count($0) } == 50_000)
        }
    }

    /// The add path reads a request's whole group back, so rows of one group must not be a request each.
    @Test(arguments: [1_000, 2_000, 10_000]) func manaBoxRowsOfOneGroup(_ count: Int) async throws {
        try await TemporaryFolder.use { folder in
            let print = try Self.prints()[0]
            let phone = try TestPhone(folder, store: TemporaryCatalog([print], in: folder).store)
            let row = "\(print.name),\(print.setCode),\(print.collectorNumber),foil,2,\(CopyID.text(print.id))\n"
            let data = Data(("Name,Set code,Collector number,Foil,Quantity,Scryfall ID\n" + String(repeating: row, count: count)).utf8)
            let preview = try await phone.service.previewManaBox(data)
            let outcome = try await Self.timed("Apply \(count) ManaBox rows of one group", budget: nil) {
                try await phone.service.applyManaBox(data, preview: preview)
            }
            #expect(outcome == .applied(ManaBoxApplied(copiesAdded: 2 * count, groupsTouched: 1, rowsSkipped: 0)))
        }
    }
}

/// The memory iOS counts against an app.
private enum MemoryFootprint {
    static var now: Int {
        var info = task_vm_info_data_t()
        var count = mach_msg_type_number_t(MemoryLayout<task_vm_info_data_t>.size / MemoryLayout<integer_t>.size)
        let result = withUnsafeMutablePointer(to: &info) { info in
            info.withMemoryRebound(to: integer_t.self, capacity: Int(count)) {
                task_info(mach_task_self_, task_flavor_t(TASK_VM_INFO), $0, &count)
            }
        }
        return result == KERN_SUCCESS ? Int(info.phys_footprint) : 0
    }

    /// The highest footprint from its start until `stop`, looked at every millisecond.
    final class Peak: Sendable {
        private let state = Mutex((highest: 0, isStopped: false))

        init() {
            Thread.detachNewThread { [self] in
                while record() { usleep(1_000) }
            }
        }

        func stop() -> Int {
            _ = record()
            return state.withLock { $0.isStopped = true; return $0.highest }
        }

        private func record() -> Bool {
            let footprint = MemoryFootprint.now
            return state.withLock { $0.highest = max($0.highest, footprint); return !$0.isStopped }
        }
    }
}
