// A print catalog over a fixture folder's catalog.json. It has no refresh overlay, so both read
// paths give the same facts.
import Foundation
import GRDB
import GrimoireData
@testable import GrimoirePortability

struct FixturePrintCatalog: PrintCatalog {
    let facts: [UUID: PrintFacts]

    init(folder: String) throws {
        struct Entry: Decodable {
            let id: UUID, oracle_card_id: UUID
            let name: String, oracle_name: String?, face_names: [String]?
            let set_code: String, collector_number: String, finishes: [Finish]
        }
        let file = try ContractFixtures.object(
            ContractFixtures.object(ContractFixtures.data("\(folder)/catalog.json")), requiring: ["prints"], in: folder)
        var facts: [UUID: PrintFacts] = [:]
        for value in try ContractFixtures.objects(file["prints"], in: folder) {
            let object = try ContractFixtures.object(
                value, requiring: ["id", "oracle_card_id", "name", "set_code", "collector_number", "finishes"],
                allowing: ["oracle_name", "face_names", "synthetic"], in: "\(folder)/catalog.json")
            let entry = try ContractFixtures.decode(Entry.self, from: object)
            guard facts[entry.id] == nil else { throw FixtureError("\(folder)/catalog.json: \(entry.id) twice") }
            // The backup's catalog has no Oracle or face names, which only a ManaBox import reads.
            facts[entry.id] = PrintFacts(
                id: entry.id, oracleID: entry.oracle_card_id, name: entry.name, oracleName: entry.oracle_name ?? entry.name,
                faceNames: entry.face_names ?? [], setCode: entry.set_code, collectorNumber: entry.collector_number,
                finishes: entry.finishes)
        }
        self.facts = facts
    }

    func prints(ids: Set<UUID>) async throws -> [UUID: PrintFacts] {
        facts.filter { ids.contains($0.key) }
    }

    func prints(setCodes: Set<String>) async throws -> [PrintFacts] {
        let wanted = setCodes.map(TextCase.upper)
        return facts.values
            .filter { print in wanted.contains { PortabilityText.isSame($0, TextCase.upper(print.setCode)) } }
            .sorted { CopyID.precedes($0.id, $1.id) }
    }

    func basePrints(ids: Set<UUID>) async throws -> [UUID: PrintFacts] { try await prints(ids: ids) }

    func applyingOverlay(to base: [UUID: PrintFacts], in db: Database) throws -> [UUID: PrintFacts] { base }
}
