// Grouping by the eight fields, the representative, copy order, and print state (task 6.3;
// design, Decision 11, and `collection-management` "Per-Copy Persistence And Exact Grouping").
import Foundation
import Testing
import GrimoireData
@testable import GrimoireCollection

@Suite struct GroupingTests {
    let fixture: CollectionCatalogFixture
    let prints: [UUID: EffectivePrint]

    init() async throws {
        fixture = try CollectionCatalogFixture()
        prints = try await fixture.effective.prints(ids: Set(CollectionCatalogFixture.namedPrints))
    }

    private func groups(_ copies: [Copy], catalogAvailable: Bool = true) -> [CollectionGroup] {
        Grouping.groups(copies: copies, prints: catalogAvailable ? prints : [:], catalogAvailable: catalogAvailable)
    }

    @Test func copiesDifferingInAnyOfTheEightFieldsAreSeparateGroups() {
        let base = makeCopy(copyID(1))
        var variants: [Copy] = []
        func variant(_ n: Int, _ change: (inout Copy) -> Void) {
            var copy = base
            copy.id = UUID(uuidString: copyID(n))!
            change(&copy)
            variants.append(copy)
        }
        variant(2) { $0.game = "other" }
        variant(3) { $0.name = "Ember Spark Too" }
        variant(4) { $0.setCode = "TSU" }
        variant(5) { $0.collectorNumber = "1a" }
        variant(6) { $0.catalogPrintID = CollectionCatalogFixture.foilMissing }
        variant(7) { $0.finish = .foil }
        variant(8) { $0.condition = .damaged }
        variant(9) { $0.notes = "binder 3" }
        // And one exact duplicate of the base, which joins its group.
        variant(10) { _ in }

        let result = groups([base] + variants)
        #expect(result.count == 9)
        let baseGroup = result.first { $0.representativeID == base.id }
        #expect(baseGroup?.copies.map(\.id) == [base.id, UUID(uuidString: copyID(10))!])
        #expect(result.filter { $0.representativeID != base.id }.allSatisfy { $0.copyCount == 1 })
    }

    @Test func aNilAndAnEmptyLookingValueDiffer() {
        let copies = [
            makeCopy(copyID(1), notes: nil),
            makeCopy(copyID(2), notes: " "),
            makeCopy(copyID(3), setCode: nil),
            makeCopy(copyID(4), setCode: " "),
            makeCopy(copyID(5), collectorNumber: nil),
            makeCopy(copyID(6), collectorNumber: ""),
        ]
        #expect(groups(copies).count == 6)
    }

    @Test func textIsComparedByScalarsNotByCanonicalEquivalence() {
        // "é" precomposed (U+00E9) and decomposed (e + U+0301) are equal Swift strings but
        // different stored text, so they are different groups, as on the web.
        let copies = [
            makeCopy(copyID(1), name: "Caf\u{E9}"),
            makeCopy(copyID(2), name: "Cafe\u{301}"),
            makeCopy(copyID(3), notes: "\u{E9}"),
            makeCopy(copyID(4), notes: "e\u{301}"),
        ]
        #expect(groups(copies).count == 4)
    }

    @Test func theRepresentativeIsTheLowestIDInLowerCaseTextOrder() {
        let ids = [
            "f0000000-0000-4000-8000-000000000000",
            "0a000000-0000-4000-8000-000000000000",
            "09000000-0000-4000-8000-00000000000f",
            "09000000-0000-4000-8000-00000000000a",
        ]
        // The lowest id is inserted last, so neither insertion order nor list order picks it.
        let copies = ids.enumerated().map { index, id in makeCopy(id, inserted: TimeInterval(index)) }
        let result = groups(copies.reversed())
        #expect(result.count == 1)
        #expect(result[0].representativeID == UUID(uuidString: "09000000-0000-4000-8000-00000000000a")!)
        #expect(result[0].id == result[0].representativeID)
    }

    @Test func aGroupsCopiesAreInInsertionThenIDOrder() {
        let copies = [
            makeCopy(copyID(5), inserted: 10),
            makeCopy(copyID(3), inserted: 20),
            makeCopy(copyID(9), inserted: 0),
            makeCopy(copyID(4), inserted: 10),
        ]
        let result = groups(copies)
        #expect(result.count == 1)
        #expect(result[0].copies.map(\.id) == [9, 4, 5, 3].map { UUID(uuidString: copyID($0))! })
        #expect(result[0].copyCount == 4)
        #expect(result[0].newestInsertedAt == CollectionCatalogFixture.sourceDate.addingTimeInterval(20))
        // The representative is the lowest id, not the oldest copy.
        #expect(result[0].representativeID == UUID(uuidString: copyID(3))!)
    }

    @Test func aGroupCarriesItsFieldsPrintAndValuation() throws {
        let copies = [
            makeCopy(copyID(1), print: CollectionCatalogFixture.foilMissing, finish: .foil, condition: .lightPlayed, notes: "n", inserted: 0),
            makeCopy(copyID(2), print: CollectionCatalogFixture.foilMissing, finish: .foil, condition: .lightPlayed, notes: "n", inserted: 1),
            makeCopy(copyID(3), print: CollectionCatalogFixture.foilMissing, finish: .foil, condition: .lightPlayed, notes: "n", inserted: 2),
        ]
        let group = try #require(groups(copies).first)
        #expect(group.game == "mtg")
        #expect(group.name == "Ember Spark")
        #expect(group.setCode == "TST")
        #expect(group.collectorNumber == "1")
        #expect(group.catalogPrintID == CollectionCatalogFixture.foilMissing)
        #expect(group.finish == .foil)
        #expect(group.condition == .lightPlayed)
        #expect(group.notes == "n")
        #expect(group.print?.id == CollectionCatalogFixture.foilMissing)
        #expect(group.valuation.status == .priced)
        #expect(group.valuation.estimatedValueUSD == Decimal(string: "3.06"))
    }

    @Test func printStates() throws {
        let copies = [
            makeCopy(copyID(1), print: CollectionCatalogFixture.allPrices),
            makeCopy(copyID(2), print: CollectionCatalogFixture.absent),
            makeCopy(copyID(3), print: nil),
            makeCopy(copyID(4), game: "pokemon", name: "Pocket Critter", setCode: nil, collectorNumber: nil, print: nil),
        ]
        let byID = Dictionary(uniqueKeysWithValues: groups(copies).map { ($0.representativeID, $0) })
        let linked = try #require(byID[UUID(uuidString: copyID(1))!])
        #expect(linked.printState == .inCatalog)
        let notInCatalog = try #require(byID[UUID(uuidString: copyID(2))!])
        #expect(notInCatalog.printState == .notInCatalog)
        #expect(notInCatalog.catalogPrintID == CollectionCatalogFixture.absent)
        #expect(notInCatalog.print == nil)
        #expect(notInCatalog.valuation.status == .missingPrice)
        let noPrint = try #require(byID[UUID(uuidString: copyID(3))!])
        #expect(noPrint.printState == .noPrint)
        #expect(noPrint.valuation.status == .missingPrice)
        let manual = try #require(byID[UUID(uuidString: copyID(4))!])
        #expect(manual.printState == .manual)
        #expect(manual.valuation.status == .missingPrice)
    }

    @Test func withoutACatalogEveryGroupIsCatalogUnavailable() {
        let copies = [
            makeCopy(copyID(1), print: CollectionCatalogFixture.allPrices),
            makeCopy(copyID(2), print: nil),
            makeCopy(copyID(3), game: "pokemon", name: "Pocket Critter", print: nil),
        ]
        let result = groups(copies, catalogAvailable: false)
        #expect(result.count == 3)
        #expect(result.allSatisfy { $0.printState == .catalogUnavailable && $0.valuation.status == .missingPrice })
        #expect(result.first { $0.representativeID == UUID(uuidString: copyID(1))! }?.catalogPrintID == CollectionCatalogFixture.allPrices)
    }
}
