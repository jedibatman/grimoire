// The ManaBox contract's catalog fixture stands for the catalog the app bundles: this holds one
// to the other. A difference means that the fixture or the seed moved.
import Foundation
import GrimoireData
import GrimoirePortability
import Testing

@Suite struct BundledCatalogFactsTests {
    /// The parts of the fixture this test holds, under the file's own names.
    private struct Fixture: Decodable {
        struct Print: Decodable {
            let id: UUID, oracle_card_id: UUID
            let name: String, oracle_name: String, face_names: [String]
            let set_code: String, collector_number: String, finishes: [String]
            let synthetic: Bool
        }
        let prints: [Print]

        static func read() throws -> [Print] {
            let source = URL(filePath: #filePath).deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
                .deletingLastPathComponent()
            let file = source.appending(path: "contracts/manabox-csv/v1/catalog.json")
            return try JSONDecoder().decode(Fixture.self, from: Data(contentsOf: file)).prints
        }
    }

    /// One print's facts as text, which compares by code point where `String` would not.
    private static func facts(
        _ id: UUID, _ oracleID: UUID, _ names: [String], _ setCode: String, _ collectorNumber: String, _ finishes: [String]
    ) -> [[UInt8]] {
        ([id.uuidString, oracleID.uuidString, setCode, collectorNumber, finishes.joined(separator: ",")] + names).map { Array($0.utf8) }
    }

    @Test func theFixturesRealPrintsAreTheBundledCatalogs() async throws {
        let expected = try Fixture.read().filter { !$0.synthetic }
        #expect(expected.count == 8)
        let catalog = EffectivePrintCatalog(EffectiveCatalog(catalog: try CatalogStore.bundled(), user: nil))
        let found = try await catalog.prints(ids: Set(expected.map(\.id)))
        for print in expected {
            let bundled = try #require(found[print.id], "\(print.name) is not in the bundled catalog")
            #expect(
                Self.facts(
                    bundled.id, bundled.oracleID, [bundled.name, bundled.oracleName] + bundled.faceNames, bundled.setCode,
                    bundled.collectorNumber, bundled.finishes.map(\.rawValue))
                    == Self.facts(
                        print.id, print.oracle_card_id, [print.name, print.oracle_name] + print.face_names, print.set_code,
                        print.collector_number, print.finishes),
                "\(print.name)")
        }
    }

    @Test func theFixturesSyntheticPrintsAreNotInTheBundledCatalog() async throws {
        let synthetic = try Fixture.read().filter(\.synthetic).map(\.id)
        #expect(synthetic.count == 18)
        #expect(try await CatalogStore.bundled().existingPrintIDs(among: Set(synthetic)).isEmpty)
    }
}
