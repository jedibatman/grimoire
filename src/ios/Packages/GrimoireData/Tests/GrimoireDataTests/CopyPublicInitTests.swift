// Code outside GrimoireData creates copies through Copy's public initializer (design,
// Interfaces). This file imports the module plainly, not @testable, so it sees only the
// public interface.
import Foundation
import GrimoireData
import Testing

struct CopyPublicInitTests {
    @Test func aCopyIsCreatedThroughThePublicInitializer() throws {
        let id = UUID()
        let inserted = try #require(Timestamp.date(from: "2026-12-14T09:00:00Z"))
        let copy = Copy(
            id: id, game: "mtg", name: "Ember Spark", setCode: "LEA", collectorNumber: "161", catalogPrintID: nil,
            finish: .foil, condition: .mint, notes: "Signed", insertedAt: inserted, updatedAt: inserted)
        #expect(copy.id == id)
        #expect(copy.name == "Ember Spark")
        #expect(copy.finish == .foil)
        #expect(copy.condition == .mint)
        #expect(copy.notes == "Signed")
    }

    @Test func gameAndConditionTakeTheDesignsDefaults() throws {
        let now = try #require(Timestamp.date(from: "2026-12-14T09:00:00Z"))
        let copy = Copy(
            id: UUID(), name: "Ember Spark", setCode: nil, collectorNumber: nil, catalogPrintID: nil, finish: .nonfoil,
            notes: nil, insertedAt: now, updatedAt: now)
        #expect(copy.game == "mtg")
        #expect(copy.condition == .nearMint)
    }
}
