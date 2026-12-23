// A card's legality rows and state (change improve-ios-card-detail, Decision 2), as the web's
// legality rule and its Legality region give them.
import Testing
@testable import GrimoireData

struct CardLegalityTests {
    static let catalogData = "2026-11-27T10:06:22Z"

    @Test func theFormatsAreTheWebsInItsOrder() {
        #expect(CardLegality.formats == [
            LegalityFormat(key: "standard", label: "Standard"), LegalityFormat(key: "alchemy", label: "Alchemy"),
            LegalityFormat(key: "pioneer", label: "Pioneer"), LegalityFormat(key: "historic", label: "Historic"),
            LegalityFormat(key: "modern", label: "Modern"), LegalityFormat(key: "brawl", label: "Brawl"),
            LegalityFormat(key: "legacy", label: "Legacy"), LegalityFormat(key: "timeless", label: "Timeless"),
            LegalityFormat(key: "vintage", label: "Vintage"), LegalityFormat(key: "pauper", label: "Pauper"),
            LegalityFormat(key: "commander", label: "Commander"), LegalityFormat(key: "penny", label: "Penny"),
            LegalityFormat(key: "oathbreaker", label: "Oathbreaker"),
        ])
    }

    @Test func eachFormatHasARowAndOneTheCardLacksIsNotLegal() {
        let rows = CardLegality.rows([
            "modern": .legal, "vintage": .restricted, "legacy": .banned, "standard": .notLegal, "duel": .legal,
        ])
        #expect(rows.map(\.format) == CardLegality.formats)
        #expect(rows.map(\.id) == CardLegality.formats.map(\.key))
        let given: [String: Legality] = ["modern": .legal, "vintage": .restricted, "legacy": .banned]
        for row in rows {
            #expect(row.status == given[row.format.key] ?? .notLegal, "\(row.format.label)")
        }
    }

    @Test func aCardWithNoLegalitiesIsNotLegalAnywhere() {
        let rows = CardLegality.rows([:])
        #expect(rows.count == 13)
        #expect(rows.allSatisfy { $0.status == .notLegal })
    }

    @Test func theStatusesReadAsOnTheWeb() {
        #expect([Legality.legal, .notLegal, .restricted, .banned].map(\.displayText)
            == ["Legal", "Not legal", "Restricted", "Banned"])
    }

    @Test(arguments: [nil, catalogData, "not a time"])
    func legalityDoesNotApplyBeforeTheFirstRelease(dataAsOf: String?) {
        #expect(CardLegality.state(firstRelease: nil, catalogDataAsOf: dataAsOf) == .releasePending)
    }

    @Test(arguments: ["2026-11-27", "2026-11-28"])
    func aReleaseOnOrAfterTheDataDateIsPending(firstRelease: String) {
        #expect(CardLegality.state(firstRelease: firstRelease, catalogDataAsOf: Self.catalogData)
            == .refreshPending(firstRelease: firstRelease))
    }

    @Test func aReleaseBeforeTheDataDateIsCurrent() {
        #expect(CardLegality.state(firstRelease: "2026-11-26", catalogDataAsOf: Self.catalogData) == .current)
    }

    /// The catalog build always writes the `Z` form; an offset is not read.
    @Test(arguments: [nil, "2026-11-27T10:06:22+00:00", ""])
    func anUnknownDataDateIsCurrent(dataAsOf: String?) {
        #expect(CardLegality.state(firstRelease: "2026-11-28", catalogDataAsOf: dataAsOf) == .current)
    }
}
