// The Name, Highest Value, and Recently Added orders (task 6.5; design, Decision 11): the Name
// order is the web's grouped list order (CollectionSql's ORDER BY), and Highest Value ties use
// the web's CollectionOrderingProductRule identity key, with its CollectionRuleTests examples.
import Foundation
import Testing
import GrimoireData
@testable import GrimoireCollection

@Suite struct OrderingTests {
    /// A one-copy group with these fields; `value` nil is unpriced.
    private func group(
        _ name: String, value: String? = nil, setCode: String? = "TST", number: String? = "1",
        finish: Finish = .nonfoil, condition: Condition = .nearMint, notes: String? = nil,
        inserted: TimeInterval = 0, id: Int? = nil
    ) -> CollectionGroup {
        let copy = makeCopy(
            id.map(copyID) ?? UUID().uuidString.lowercased(), name: name, setCode: setCode, collectorNumber: number, finish: finish,
            condition: condition, notes: notes, inserted: inserted)
        let estimate = value.map { Decimal(string: $0, locale: Locale(identifier: "en_US_POSIX"))! }
        return CollectionGroup(
            representativeID: copy.id, copies: [copy], game: copy.game, name: name, setCode: setCode,
            collectorNumber: number, catalogPrintID: copy.catalogPrintID, finish: finish, condition: condition,
            notes: notes, print: nil,
            valuation: estimate.map { Valuation(status: .priced, unitPriceUSD: $0, estimatedValueUSD: $0) } ?? .missingPrice,
            newestInsertedAt: copy.insertedAt, catalogAvailable: true)
    }

    private func label(_ group: CollectionGroup) -> String {
        group.notes.map { "\(group.name):\($0)" } ?? group.name
    }

    /// Whether `left` comes before `right` in the Name order.
    private func before(_ left: CollectionGroup, _ right: CollectionGroup) -> Bool {
        Ordering.sorted([right, left], by: .name).map(\.id) == [left.id, right.id]
            && Ordering.sorted([left, right], by: .name).map(\.id) == [left.id, right.id]
    }

    // The web's ValueOrderPutsUnpricedLastAndIsStable.
    @Test func valueOrderPutsUnpricedLastWithTiesInIdentityOrder() {
        let groups = [
            group("a"),
            group("b", value: "1.00"),
            group("c", value: "5.00"),
            group("a", value: "1.00"),
            group("a", notes: "z"),
        ]
        #expect(Ordering.sorted(groups, by: .value).map(label) == ["c", "a", "b", "a:z", "a"])
        #expect(Ordering.sorted(groups.reversed(), by: .value).map(label) == ["c", "a", "b", "a:z", "a"])
    }

    // The web's ValueOrderComparesDecimalValueNotScale.
    @Test func valueOrderComparesDecimalValueNotScale() {
        let groups = [group("b", value: "1.0"), group("a", value: "1.00")]
        #expect(Ordering.sorted(groups, by: .value).map(\.name) == ["a", "b"])
    }

    @Test func valueOrderIsDescendingByEstimate() {
        let groups = [group("x", value: "0.30"), group("y", value: "12.00"), group("z", value: "2.5"), group("w")]
        #expect(Ordering.sorted(groups, by: .value).map(\.name) == ["y", "z", "x", "w"])
    }

    // The web's IdentityKeyDowncasesNameAndNotesAndPutsPresentNotesFirst, for value ties.
    @Test func valueTiesLowerCaseNameAndNotesAndPutNilSetCodesFirst() {
        let ties = [group("x", value: "1.00", notes: "B"), group("x", value: "1.00", notes: "a")]
        #expect(Ordering.sorted(ties, by: .value).map(label) == ["x:a", "x:B"])
        let sets = [group("x", value: "1.00", setCode: "A"), group("x", value: "1.00", setCode: nil)]
        #expect(Ordering.sorted(sets, by: .value).map(\.setCode) == [nil, "A"])
    }

    // The web sorts its Name-ordered list by value and the identity key, stably: groups that tie
    // on both keep the Name order, never the representative id's.
    @Test func valueTiesOnTheWholeIdentityKeyKeepTheNameOrder() {
        let ties = [group("x", value: "1.00", notes: "note", id: 1), group("x", value: "1.00", notes: "Note", id: 2)]
        #expect(Ordering.sorted(ties, by: .value).map(label) == ["x:Note", "x:note"])
        #expect(Ordering.sorted(ties.reversed(), by: .value).map(label) == ["x:Note", "x:note"])
    }

    // The web's list order: ORDER BY lower(name), set_code, collector_number, finish, condition,
    // notes, each as stored with nulls last.
    @Test func nameOrderLowerCasesOnlyTheNameAndPutsNilsLast() {
        #expect(before(group("apple"), group("Banana")))
        #expect(before(group("x", notes: "B"), group("x", notes: "a")))
        #expect(before(group("x", notes: "zzz"), group("x")))
        #expect(before(group("x", setCode: "A"), group("x", setCode: nil)))
    }

    // The web's IdentityKeyComparesUtf8Bytes. UTF-16 order would put U+1F600 first.
    @Test func nameOrderComparesUTF8Bytes() {
        #expect(before(group("\u{FF5E}"), group("\u{1F600}")))
        // Swift's String order is canonical, not by bytes: a decomposed é sorts by its bytes here.
        #expect(before(group("e\u{301}"), group("\u{E9}")))
    }

    @Test func nameOrderComparesTheFieldsInTurn() {
        // Name first, whatever the later fields.
        #expect(before(group("Alpha", setCode: "ZZZ"), group("beta", setCode: "AAA")))
        // Then the set code, as stored (upper case).
        #expect(before(group("x", setCode: "A"), group("x", setCode: "B")))
        // Then the collector number, nil last.
        #expect(before(group("x", number: "1"), group("x", number: nil)))
        #expect(before(group("x", number: "10"), group("x", number: "9")))
        // Then the finish token: etched, foil, nonfoil, unknown.
        #expect(before(group("x", finish: .etched), group("x", finish: .foil)))
        #expect(before(group("x", finish: .foil), group("x", finish: .nonfoil)))
        #expect(before(group("x", finish: .nonfoil), group("x", finish: .unknown)))
        // Then the condition token: damaged, heavily_played, light_played, mint, moderately_played, near_mint.
        #expect(before(group("x", condition: .damaged), group("x", condition: .heavilyPlayed)))
        #expect(before(group("x", condition: .lightPlayed), group("x", condition: .mint)))
        #expect(before(group("x", condition: .mint), group("x", condition: .moderatelyPlayed)))
        #expect(before(group("x", condition: .moderatelyPlayed), group("x", condition: .nearMint)))
        // Then the notes, as stored.
        #expect(before(group("x", notes: "Binder 2"), group("x", notes: "binder 1")))
    }

    @Test func nameOrderLowerCasesAsTheWebsDowncase() {
        // Downcase gives U+0130 as i + U+0307, which sorts before "i̇a"; .NET's invariant
        // lower case (U+0130 kept, bytes C4 B0) would sort it after.
        #expect(before(group("\u{130}"), group("i\u{307}a")))
        #expect(before(group("i\u{307}a"), group("\u{130}b")))
        // No final sigma: "ΑΣ" lowers to "ασ", which sorts after "ας" (U+03C2 before U+03C3).
        #expect(before(group("\u{3B1}\u{3C2}"), group("\u{391}\u{3A3}")))
    }

    @Test func recentlyAddedPutsTheNewestFirstWithTiesInNameOrder() {
        let groups = [
            group("b", inserted: 10),
            group("c", inserted: 30),
            group("a", inserted: 10),
            group("d", inserted: 20),
        ]
        #expect(Ordering.sorted(groups, by: .recent).map(\.name) == ["c", "d", "a", "b"])
        // The Name order, not the identity key: notes as stored.
        let ties = [group("x", notes: "a", inserted: 10), group("x", notes: "B", inserted: 10)]
        #expect(Ordering.sorted(ties, by: .recent).map(label) == ["x:B", "x:a"])
    }

    @Test func fullTiesFallBackToTheRepresentativeID() {
        // Two groups can share every ordered field (they differ in game or print); the lower id comes first.
        let first = group("x", id: 0x100)
        let second = group("x", id: 0x0ff)
        #expect(Ordering.sorted([first, second], by: .name).map(\.id) == [second.id, first.id])
        #expect(Ordering.sorted([second, first], by: .name).map(\.id) == [second.id, first.id])
    }
}
