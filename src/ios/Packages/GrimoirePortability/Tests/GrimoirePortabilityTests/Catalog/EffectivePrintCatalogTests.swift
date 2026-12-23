// The app's print catalog over real catalog files made from the shared fixtures' prints, which
// must give the facts the fixtures give and the outcomes the shared cases expect.
import Foundation
import GRDB
import GrimoireData
import Testing
@testable import GrimoirePortability

@Suite struct EffectivePrintCatalogTests {
    /// The fixture's prints, both as they are and through a catalog file with an empty overlay.
    private struct Prints {
        let fixture: FixturePrintCatalog, user: UserDatabase, catalog: EffectivePrintCatalog
        var ids: Set<UUID> { Set(fixture.facts.keys) }

        init(_ fixtureFolder: String, in folder: URL) throws {
            fixture = try FixturePrintCatalog(folder: fixtureFolder)
            user = try UserDatabase.inMemory()
            catalog = EffectivePrintCatalog(EffectiveCatalog(
                catalog: try TemporaryCatalog(fixture.facts.values, in: folder).store, user: user))
        }

        /// The facts an apply plans with.
        func inTransaction(_ ids: Set<UUID>) async throws -> [UUID: PrintFacts] {
            let base = try await catalog.basePrints(ids: ids)
            return try await user.writer.write { try catalog.applyingOverlay(to: base, in: $0) }
        }
    }

    private static let folders = [BackupContract.folder, ManaBoxContract.folder]

    @Test(arguments: folders)
    func bothReadPathsGiveTheFixturesFacts(_ fixtureFolder: String) async throws {
        try await TemporaryFolder.use { folder in
            let prints = try Prints(fixtureFolder, in: folder)
            #expect(prints.ids.count == (fixtureFolder == BackupContract.folder ? 4 : 26))
            let unknown = try #require(UUID(uuidString: "ffffffff-ffff-4fff-8fff-ffffffffffff"))
            #expect(try await prints.catalog.prints(ids: prints.ids.union([unknown])) == prints.fixture.facts)
            #expect(try await prints.inTransaction(prints.ids.union([unknown])) == prints.fixture.facts)
            #expect(try await prints.catalog.prints(ids: []) == [:])
            #expect(try await prints.catalog.basePrints(ids: []) == [:])
            #expect(prints.fixture.facts.values.contains { !$0.faceNames.isEmpty } == (fixtureFolder == ManaBoxContract.folder))
        }
    }

    @Test(arguments: folders)
    func aSetGivesEveryPrintInIt(_ fixtureFolder: String) async throws {
        try await TemporaryFolder.use { folder in
            let prints = try Prints(fixtureFolder, in: folder)
            func check(_ codes: Set<String>) async throws {
                let found = try await prints.catalog.prints(setCodes: codes).sorted { CopyID.precedes($0.id, $1.id) }
                #expect(found == (try await prints.fixture.prints(setCodes: codes)), "\(codes)")
            }
            let codes = Set(prints.fixture.facts.values.map(\.setCode))
            for code in codes { try await check([code]) }
            try await check(codes)
            try await check(Set(codes.map(TextCase.lower)))
            // Each is compared by its upper case: the dotless ı is an I, and the Kelvin sign no K.
            try await check(["\u{131}ko", "I\u{212A}O", "", "NOPE", "sta"])
            #expect(try await prints.catalog.prints(setCodes: []).isEmpty)

            // The long s has the capital S in Unicode, but not in the web's upper case.
            #expect(try await prints.catalog.prints(setCodes: ["\u{17F}TA"]).isEmpty)

            // The two spellings of É are equal to Swift, but not to the catalog.
            let accented = PrintFacts(
                id: TestPhone.id(1), oracleID: TestPhone.id(2), name: "Print", oracleName: "Print", faceNames: [], setCode: "\u{E9}x",
                collectorNumber: "1", finishes: [.foil])
            let store = try TemporaryCatalog([accented], in: folder, name: "accented", sha256: "b").store
            let catalog = EffectivePrintCatalog(EffectiveCatalog(catalog: store, user: nil))
            #expect(try await catalog.prints(setCodes: ["E\u{301}X"]).isEmpty)
            #expect(try await catalog.prints(setCodes: ["\u{C9}X"]).map(\.id) == [accented.id])
        }
    }

    /// More prints than one statement reads, of cards that share their prints' sets.
    @Test func manyPrintsAreReadWithTheirOwnNames() async throws {
        try await TemporaryFolder.use { folder in
            let facts = try (0..<1_203).map { number in
                let card = number / 2
                return PrintFacts(
                    id: try #require(CopyID.parse(BackupText.id(number + 1))),
                    oracleID: try #require(CopyID.parse(BackupText.id(100_000 + card))), name: "Print \(number)", oracleName: "Card \(card)",
                    faceNames: card.isMultiple(of: 3) ? (0..<12).map { "Face \($0) of \(card)" } : [],
                    setCode: "S\(number % 7)", collectorNumber: "\(number)\u{2605}", finishes: [[], [.foil], [.nonfoil, .etched]][number % 3])
            }
            let catalog = EffectivePrintCatalog(EffectiveCatalog(catalog: try TemporaryCatalog(facts, in: folder).store, user: nil))
            let byID = Dictionary(uniqueKeysWithValues: facts.map { ($0.id, $0) })
            #expect(try await catalog.prints(ids: Set(byID.keys)) == byID)
            #expect(try await catalog.basePrints(ids: Set(byID.keys)) == byID)
            let sets = try await catalog.prints(setCodes: ["S1", "s4"])
            #expect(sets.count == 344)
            #expect(Dictionary(uniqueKeysWithValues: sets.map { ($0.id, $0) }) == byID.filter { ["S1", "S4"].contains($0.value.setCode) })
        }
    }

    @Test func aRefreshedPrintHasItsNewFinishesOnBothPaths() async throws {
        try await TemporaryFolder.use { folder in
            let prints = try Prints(ManaBoxContract.folder, in: folder)
            let original = try #require(prints.fixture.facts.values.first { $0.finishes == [.nonfoil, .foil] })
            try await prints.user.writer.write { try refresh(original.id, finishes: [.nonfoil, .foil, .etched], in: $0) }
            let refreshed = PrintFacts(
                id: original.id, oracleID: original.oracleID, name: original.name, oracleName: original.oracleName,
                faceNames: original.faceNames, setCode: original.setCode, collectorNumber: original.collectorNumber,
                finishes: [.nonfoil, .foil, .etched])
            let expected = prints.fixture.facts.merging([original.id: refreshed]) { $1 }
            #expect(try await prints.catalog.prints(ids: prints.ids) == expected)
            #expect(try await prints.inTransaction(prints.ids) == expected)
            #expect(try await prints.catalog.prints(setCodes: [original.setCode]).contains(refreshed))
            #expect(try await prints.catalog.basePrints(ids: prints.ids) == prints.fixture.facts)
        }
    }

    @Test func noCatalogHoldsNoPrint() async throws {
        let catalog = EffectivePrintCatalog(EffectiveCatalog(catalog: nil, user: nil))
        let id = try #require(CopyID.parse(BackupText.id(1)))
        #expect(try await catalog.prints(ids: [id]) == [:])
        #expect(try await catalog.basePrints(ids: [id]) == [:])
        #expect(try await catalog.prints(setCodes: ["STA"]).isEmpty)
    }

    // The shared cases

    @Test func everyBackupCaseHasItsOutcomeThroughACatalogFile() async throws {
        try await TemporaryFolder.use { folder in
            try await BackupCasesTests.checkEveryPhoneCase(with: try Prints(BackupContract.folder, in: folder).catalog)
        }
    }

    @Test func everyManaBoxCaseHasItsOutcomeThroughACatalogFile() async throws {
        try await TemporaryFolder.use { folder in
            try await ManaBoxCasesTests.checkEveryPhoneCase(with: try Prints(ManaBoxContract.folder, in: folder).catalog)
        }
    }
}
