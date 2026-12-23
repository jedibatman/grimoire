// The catalog facts the importers need (design, Decision 1). The app reads them from the
// bundled catalog and its refresh overlay, the tests from a fixture's catalog.json.
import Foundation
import GRDB
import GrimoireData

public struct PrintFacts: Sendable, Equatable {
    public let id: UUID, oracleID: UUID
    public let name: String                              // the print's canonical name
    public let oracleName: String, faceNames: [String]   // the names the ManaBox name check accepts
    public let setCode: String                           // upper case
    public let collectorNumber: String
    public let finishes: [Finish]                        // advertised, in nonfoil, foil, etched order; empty when none

    /// Texts compare by code point, so a catalog that respells a name differs from the one before it.
    public static func == (a: PrintFacts, b: PrintFacts) -> Bool {
        a.id == b.id && a.oracleID == b.oracleID && a.finishes == b.finishes
            && PortabilityText.isSame(a.name, b.name) && PortabilityText.isSame(a.oracleName, b.oracleName)
            && a.faceNames.elementsEqual(b.faceNames, by: PortabilityText.isSame)
            && PortabilityText.isSame(a.setCode, b.setCode) && PortabilityText.isSame(a.collectorNumber, b.collectorNumber)
    }
}

/// Every read takes and answers sets, so an import never queries once per row.
public protocol PrintCatalog: Sendable {
    /// The prints of those ids the catalog holds, with the refresh overlay's finishes.
    func prints(ids: Set<UUID>) async throws -> [UUID: PrintFacts]

    /// Every print of each set, with the refresh overlay's finishes. Codes compare by `TextCase.upper`.
    func prints(setCodes: Set<String>) async throws -> [PrintFacts]

    /// The prints of those ids as the bundled catalog has them, without the overlay. A backup's
    /// apply reads them before its write transaction, which cannot wait for this.
    func basePrints(ids: Set<UUID>) async throws -> [UUID: PrintFacts]

    /// `base` with each print's finishes as the overlay read through `db` has them.
    func applyingOverlay(to base: [UUID: PrintFacts], in db: Database) throws -> [UUID: PrintFacts]
}
