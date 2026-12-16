// Search filter options and set-and-number lookup (change add-ios-catalog-and-collection,
// Decisions 3 and 4): rarities in the web's order, the web's top-level types, sets newest
// first, the symbol list, and `printsBySetAndNumber`.
import Foundation
import Testing
@testable import GrimoireData

struct SearchOptionsTests {
    @Test func raritiesComeInTheWebsOrderWithUnknownRaritiesLast() async throws {
        let fixture = try SearchFixture()
        let search = CatalogSearch(catalog: fixture.catalog)
        #expect(try await search.rarityOptions() == ["common", "uncommon", "rare", "mythic", "special", "bonus"])
        #expect(SearchOptions.sortRarities(["zeta", "bonus", "rare", "special", "common", "mythic", "uncommon", "rare"])
            == ["common", "uncommon", "rare", "mythic", "special", "bonus", "zeta"])
    }

    @Test func typeOptionsAreTheCapitalizedWordsBeforeTheDashDistinctInBinaryOrder() async throws {
        #expect(SearchOptions.topLevelTypes(["Legendary Creature — Elf"]) == ["Creature", "Legendary"])
        #expect(SearchOptions.topLevelTypes(["Legendary Creature — Elf", "Creature — Elf Druid", nil]) == ["Creature", "Legendary"])
        // Only an em dash between whitespace ends the types; only ASCII capitalized words count.
        #expect(SearchOptions.topLevelTypes(["Artifact Creature—Golem"]) == ["Artifact"])
        #expect(SearchOptions.topLevelTypes(["Instant // Sorcery", "Élan Spell", "TOKEN Thing", "Basic Land — Plains Forest"])
            == ["Basic", "Instant", "Land", "Sorcery", "Spell", "Thing"])
        #expect(SearchOptions.topLevelTypes(["Zeta Alpha", "Beta"]) == ["Alpha", "Beta", "Zeta"])

        let fixture = try SearchFixture()
        let search = CatalogSearch(catalog: fixture.catalog)
        // Gallery Study's `Card // Card` is left out: its layout is art_series, as the web's type lines leave it.
        let expected = ["Artifact", "Creature", "Enchantment", "Instant", "Legendary", "Sorcery", "Token"]
        #expect(try await search.typeOptions() == expected)
        #expect(try await search.typeOptions() == expected)
    }

    @Test func setOptionsAreTheSetsWithPrintsUndatedFirstThenNewestFirstThenByCode() async throws {
        let fixture = try SearchFixture()
        let search = CatalogSearch(catalog: fixture.catalog)
        let sets = try await search.setOptions()
        // emx has no print; mmx has no release date, so it comes first, as the web's PostgreSQL order puts it.
        #expect(sets.map(\.code) == ["mmx", "tkx", "qxb", "aqx", "pgx", "qxa", "m10"])
        #expect(sets[1].name == "Invented Tokens")
        #expect(sets[1].releasedAt == "2016-01-15")
    }

    @Test func symbolsMapEachSymbolToItsEnglishText() async throws {
        let fixture = try SearchFixture()
        let search = CatalogSearch(catalog: fixture.catalog)
        let symbols = try await search.symbols()
        #expect(symbols["{R}"] == "an invented red symbol")
        #expect(symbols == ["{R}": "an invented red symbol", "{G}": "an invented green symbol"])
    }

    @Test func printsBySetAndNumberReadsTheSetCodeThenTheCollectorNumber() async throws {
        let fixture = try SearchFixture()
        let search = CatalogSearch(catalog: fixture.catalog)
        #expect(try await search.printsBySetAndNumber("m10 146").map(\.id) == [SearchFixture.hollowIdolM10])
        #expect(try await search.printsBySetAndNumber("M10 146").map(\.id) == [SearchFixture.hollowIdolM10])
        #expect(try await search.printsBySetAndNumber("  m10   146 ").map(\.id) == [SearchFixture.hollowIdolM10])
        #expect(try await search.printsBySetAndNumber("qxb 7").map(\.id) == [SearchFixture.lissomBoltQxb])
        #expect(try await search.printsBySetAndNumber("m10").isEmpty)
        #expect(try await search.printsBySetAndNumber("m10 999").isEmpty)
        #expect(try await search.printsBySetAndNumber("").isEmpty)
    }
}
