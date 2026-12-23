// A print link that no catalog on the phone resolves survives everything this app does with it
// (design, Decision 7).
import Foundation
import GRDB
import GrimoireData
import Testing
@testable import GrimoirePortability

@Suite struct UnresolvedLinkTests {
    @Test func anUnresolvedLinkOutlivesANewCatalogAnotherMergeAndAnExport() async throws {
        try await TemporaryFolder.use { folder in
            let prints = try FixturePrintCatalog(folder: BackupContract.folder).facts
            let print = "ffffffff-ffff-4fff-8fff-ffffffffffff"
            func phone(_ name: String, sha256: Character) throws -> (phone: TestPhone, store: CatalogStore) {
                let store = try TemporaryCatalog(prints.values, in: folder, name: name, sha256: sha256).store
                return (try TestPhone(folder, catalog: EffectivePrintCatalog(EffectiveCatalog(catalog: store, user: nil))), store)
            }
            let (first, firstCatalog) = try phone("first", sha256: "a")
            _ = try await first.user.reconcile(with: firstCatalog)
            func link() throws -> [String?] {
                try first.user.writer.read { try String?.fetchAll($0, sql: "SELECT catalog_print_id FROM copies") }
            }

            // The file writes the id in capitals.
            let file = BackupText.file(copies: [BackupText.copy(["catalog_print_id": #""\#(TextCase.upper(print))""#])])
            let preview = try await first.preview(file, .merge)
            #expect(preview.plan.rows[0].warnings.map(\.warning) == [.printNotInCatalog])
            #expect(try await first.apply(file, .merge).counts == [1, 0, 0, 0, 0, 0])
            #expect(try link() == [print])
            let stored = try first.copies()

            // The app starts again with another catalog, which lacks the print too.
            let (second, secondCatalog) = try phone("second", sha256: "b")
            let reconciled = try await second.user.reconcile(with: secondCatalog)
            #expect(reconciled.catalogChanged && !reconciled.firstInstall)
            #expect(reconciled.unresolvedCopies == 1)
            #expect(try link() == [print])

            #expect(try await second.apply(file, .merge).counts == [0, 0, 0, 1, 0, 0])
            #expect(try link() == [print])

            let export = try Data(contentsOf: try await second.service.exportBackup(progress: nil).fileURL)
            #expect(String(decoding: export, as: UTF8.self).contains(#""catalog_print_id":"\#(print)""#))
            #expect(BackupReader.read(export).rows.map(\.copy) == stored)

            // Nor does a replace with that export, or with its own safety backup, clear it.
            let applied = try await second.apply(export, .replace)
            #expect(applied.counts == [0, 0, 0, 1, 0, 0])
            try second.execute("DELETE FROM copies")
            try await second.apply(try Data(contentsOf: try #require(applied.safetyBackupURL)), .replace)
            #expect(try second.copies() == stored)
        }
    }
}
