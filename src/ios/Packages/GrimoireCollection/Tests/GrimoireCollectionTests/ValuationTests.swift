// Valuation and USD display (task 6.2; design, Decision 12 and Global Constraints, Valuation),
// with the web's CollectionValuationProductRule examples.
import Foundation
import Testing
import GrimoireData
@testable import GrimoireCollection

@Suite struct ValuationTests {
    let fixture: CollectionCatalogFixture

    init() throws {
        fixture = try CollectionCatalogFixture()
    }

    private func print(_ id: UUID) async throws -> EffectivePrint? {
        try await fixture.effective.print(id: id)
    }

    private func decimal(_ text: String) -> Decimal {
        Decimal(string: text, locale: Locale(identifier: "en_US_POSIX"))!
    }

    @Test(arguments: [
        (CollectionCatalogFixture.allPrices, Finish.nonfoil, "1.00"),
        (CollectionCatalogFixture.allPrices, Finish.foil, "2.50"),
        (CollectionCatalogFixture.allPrices, Finish.etched, "3.75"),
        // Foil falls back to USD.
        (CollectionCatalogFixture.foilMissing, Finish.foil, "1.20"),
        (CollectionCatalogFixture.etchedAndFoilMissing, Finish.foil, "0.80"),
        // Etched takes its own price, then foil, then USD.
        (CollectionCatalogFixture.foilMissing, Finish.etched, "3.00"),
        (CollectionCatalogFixture.foilOnly, Finish.etched, "4.00"),
        (CollectionCatalogFixture.etchedAndFoilMissing, Finish.etched, "0.80"),
        (CollectionCatalogFixture.etchedOnly, Finish.etched, "5.00"),
        // Nonfoil takes only USD; valuation does not check the finish list.
        (CollectionCatalogFixture.noFinishes, Finish.nonfoil, "2.00"),
        (CollectionCatalogFixture.nonfoilOnly, Finish.nonfoil, "1.50"),
    ])
    func baseUnitPricePerFinish(printID: UUID, finish: Finish, unit: String) async throws {
        let valuation = Valuation.value(copyCount: 1, finish: finish, condition: .nearMint, print: try await print(printID))
        #expect(valuation.status == .priced)
        #expect(valuation.unitPriceUSD == decimal(unit))
        #expect(valuation.estimatedValueUSD == decimal(unit))
    }

    @Test(arguments: [
        (CollectionCatalogFixture.noUSD, Finish.nonfoil),
        (CollectionCatalogFixture.noUSD, Finish.foil),
        (CollectionCatalogFixture.noUSD, Finish.etched),
        (CollectionCatalogFixture.foilOnly, Finish.nonfoil),
        (CollectionCatalogFixture.etchedOnly, Finish.foil),
        (CollectionCatalogFixture.etchedOnly, Finish.nonfoil),
    ])
    func noPriceAfterFallbackIsMissingPrice(printID: UUID, finish: Finish) async throws {
        let valuation = Valuation.value(copyCount: 2, finish: finish, condition: .nearMint, print: try await print(printID))
        #expect(valuation == Valuation(status: .missingPrice, unitPriceUSD: nil, estimatedValueUSD: nil))
    }

    @Test(arguments: [
        (Condition.mint, "1.10"),
        (Condition.nearMint, "1.00"),
        (Condition.lightPlayed, "0.85"),
        (Condition.moderatelyPlayed, "0.70"),
        (Condition.heavilyPlayed, "0.50"),
        (Condition.damaged, "0.30"),
    ])
    func conditionMultipliers(condition: Condition, multiplier: String) async throws {
        #expect(Valuation.multiplier(condition) == decimal(multiplier))
        let valuation = Valuation.value(
            copyCount: 1, finish: .nonfoil, condition: condition, print: try await print(CollectionCatalogFixture.allPrices))
        #expect(valuation.unitPriceUSD == decimal("1.00"))
        #expect(valuation.estimatedValueUSD == decimal(multiplier))
    }

    @Test func estimateIsExactDecimal() async throws {
        let valuation = Valuation.value(
            copyCount: 3, finish: .nonfoil, condition: .mint, print: try await print(CollectionCatalogFixture.nonfoilOnly))
        #expect(valuation.status == .priced)
        #expect(valuation.unitPriceUSD == decimal("1.50"))
        // 1.50 × (3 × 1.10) is exactly 4.95, with no binary floating-point residue.
        #expect(valuation.estimatedValueUSD == decimal("4.95"))
        #expect(valuation.estimatedValueUSD.map { "\($0)" } == "4.95")
    }

    @Test func threeLightPlayedFoilsWithoutAFoilPrice() async throws {
        let valuation = Valuation.value(
            copyCount: 3, finish: .foil, condition: .lightPlayed, print: try await print(CollectionCatalogFixture.foilMissing))
        #expect(valuation.status == .priced)
        #expect(valuation.unitPriceUSD == decimal("1.20"))
        #expect(valuation.estimatedValueUSD == decimal("3.06"))
    }

    @Test func unknownFinishWithAPrintIsMissingFinish() async throws {
        let valuation = Valuation.value(
            copyCount: 1, finish: .unknown, condition: .nearMint, print: try await print(CollectionCatalogFixture.allPrices))
        #expect(valuation == Valuation(status: .missingFinish, unitPriceUSD: nil, estimatedValueUSD: nil))
    }

    @Test func noPrintIsMissingPrice() {
        for finish in Finish.allCases {
            let valuation = Valuation.value(copyCount: 1, finish: finish, condition: .nearMint, print: nil)
            #expect(valuation == Valuation(status: .missingPrice, unitPriceUSD: nil, estimatedValueUSD: nil))
        }
    }

    @Test func aPrintNotInTheCatalogIsMissingPrice() async throws {
        let absent = try await print(CollectionCatalogFixture.absent)
        #expect(absent == nil)
        let valuation = Valuation.value(copyCount: 1, finish: .nonfoil, condition: .nearMint, print: absent)
        #expect(valuation.status == .missingPrice)
    }

    @Test func noCopiesIsMissingPrice() async throws {
        let valuation = Valuation.value(
            copyCount: 0, finish: .nonfoil, condition: .nearMint, print: try await print(CollectionCatalogFixture.allPrices))
        #expect(valuation.status == .missingPrice)
    }

    @Test func aRefreshedPriceOverridesTheBuildPrice() async throws {
        try await fixture.addOverlay(
            CollectionCatalogFixture.allPrices, fetchedAt: "2026-12-01T00:00:00Z", usd: "9.00", usdFoil: nil, usdEtched: nil)
        let refreshed = try await print(CollectionCatalogFixture.allPrices)
        let nonfoil = Valuation.value(copyCount: 2, finish: .nonfoil, condition: .nearMint, print: refreshed)
        #expect(nonfoil.unitPriceUSD == decimal("9.00"))
        #expect(nonfoil.estimatedValueUSD == decimal("18.00"))
        // The overlay's null foil price applies too, so foil falls back to the refreshed USD price.
        let foil = Valuation.value(copyCount: 1, finish: .foil, condition: .nearMint, print: refreshed)
        #expect(foil.unitPriceUSD == decimal("9.00"))
    }
}

@Suite struct USDFormatTests {
    private func decimal(_ text: String) -> Decimal {
        Decimal(string: text, locale: Locale(identifier: "en_US_POSIX"))!
    }

    @Test(arguments: [
        ("1234.565", "$1,234.57"),
        ("0", "$0.00"),
        ("4.95", "$4.95"),
        ("3.0600", "$3.06"),
        ("0.005", "$0.01"),
        ("0.004", "$0.00"),
        ("999.995", "$1,000.00"),
        ("1234567.891", "$1,234,567.89"),
        ("12", "$12.00"),
        ("100.5", "$100.50"),
    ])
    func usdFormatRoundsHalfUpToCents(value: String, expected: String) {
        #expect(USDFormat.string(decimal(value)) == expected)
    }
}
