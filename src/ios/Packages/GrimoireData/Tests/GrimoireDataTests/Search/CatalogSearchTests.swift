// Catalog search (change add-ios-catalog-and-collection, Decisions 3 and 4): names only, by
// word prefix and, from 3 code points, by substring; ranked exact, starts-with, other prefix
// matches, then substring-only; the web's print-aware filters; special-only cards never shown.
import Foundation
import GRDB
import Testing
@testable import GrimoireData

struct CatalogSearchTests {
    private typealias F = SearchFixture

    private static func names(_ page: CatalogSearchPage) -> [String] { page.rows.map(\.name) }

    private static func search(
        _ text: String, _ filters: CatalogSearchFilters = CatalogSearchFilters(), limit: Int = 50, offset: Int = 0
    ) async throws -> CatalogSearchPage {
        let fixture = try SearchFixture()
        return try await CatalogSearch(catalog: fixture.catalog).search(text: text, filters: filters, limit: limit, offset: offset)
    }

    @Test func wordPrefixesFindTheCardOnceWithItsPrintCount() async throws {
        let page = try await Self.search("li bo")
        #expect(Self.names(page) == ["Lissom Bolt"])
        let row = try #require(page.rows.first)
        #expect(row.oracleID == F.lissomBolt)
        #expect(row.id == F.lissomBolt)
        #expect(row.printCount == 3)
        #expect(row.manaCost == "{U}")
        #expect(row.typeLine == "Instant")
        #expect(page.hasMore == false)
        #expect(page.substringOnlyCount == 0)
    }

    @Test func anExactNameRanksAboveANameStartingWithItAboveOtherPrefixMatches() async throws {
        // Name order alone would put "Gale of the Murk" first.
        let page = try await Self.search("murk gale")
        #expect(Self.names(page) == ["Murk Gale", "Murk Galewalker", "Gale of the Murk"])
        // The exact match ignores ASCII case.
        #expect(Self.names(try await Self.search("MURK GALE")) == ["Murk Gale", "Murk Galewalker", "Gale of the Murk"])
    }

    @Test func aFaceNameFindsTheSplitCard() async throws {
        #expect(Self.names(try await Self.search("beta")) == ["Alpha // Beta"])
        #expect(Self.names(try await Self.search("alpha // be")) == ["Alpha // Beta"])
    }

    @Test func aNameWithADiacriticIsFoundWithoutIt() async throws {
        #expect(Self.names(try await Self.search("lumen")) == ["Lúmen Shard"])
        #expect(Self.names(try await Self.search("LÚMEN sh")) == ["Lúmen Shard"])
    }

    @Test func aWordOnlyInOracleTextFindsNothing() async throws {
        let page = try await Self.search(F.oracleOnlyWord)
        #expect(page.rows.isEmpty)
        #expect(page.hasMore == false)
    }

    @Test func aOneCodePointTextReturnsNoRows() async throws {
        #expect(try await Self.search("l").rows.isEmpty)
        #expect(try await Self.search("  z  ").rows.isEmpty)
        #expect(try await Self.search("l", CatalogSearchFilters(colors: ["R"])).rows.isEmpty)
    }

    @Test func aTextOver200CodePointsIsCutTo200() async throws {
        // The 201st code point is a word no name starts with; cut off, it no longer counts.
        let text = "li bo" + String(repeating: " ", count: 195) + "x"
        #expect(text.unicodeScalars.count == 201)
        #expect(SearchQuery(text).text.unicodeScalars.count == 200)
        #expect(Self.names(try await Self.search(text)) == ["Lissom Bolt"])
        // At 200 the word still counts.
        let kept = "li bo" + String(repeating: " ", count: 194) + "x"
        #expect(try await Self.search(kept).rows.isEmpty)
    }

    @Test func quotesAndStarsAreSearchedAsTextNotSyntax() async throws {
        #expect(Self.names(try await Self.search("\"lissom\" bo*")) == ["Lissom Bolt"])
        #expect(Self.names(try await Self.search("li\"\"bo")) == ["Lissom Bolt"])
        #expect(try await Self.search("\"*\"").rows.isEmpty)
        #expect(try await Self.search("NEAR(li bo)").rows.isEmpty)
        #expect(try await Self.search("name: zarn OR bolt").rows.isEmpty)
    }

    @Test func prefixMatchesComeBeforeSubstringOnlyMatches() async throws {
        let page = try await Self.search("bolt")
        // Boltcaller Rite starts with the text; Lissom Bolt has a word starting with it;
        // Zarnbolt holds it only inside a word.
        #expect(Self.names(page) == ["Boltcaller Rite", "Lissom Bolt", "Zarnbolt"])
        #expect(page.substringOnlyCount == 1)
    }

    @Test func twoCodePointsAddNoSubstringMatches() async throws {
        let page = try await Self.search("bo")
        #expect(Self.names(page) == ["Boltcaller Rite", "Lissom Bolt"])
        #expect(page.substringOnlyCount == 0)
    }

    @Test func aCardMatchedBothWaysAppearsOnceInItsPrefixTier() async throws {
        let page = try await Self.search("boltcaller")
        #expect(Self.names(page) == ["Boltcaller Rite"])
        #expect(page.substringOnlyCount == 0)
    }

    @Test func percentAndUnderscoreMatchLiterally() async throws {
        // As LIKE wildcards, each would match Lissom Bolt.
        #expect(try await Self.search("issom_bolt").rows.isEmpty)
        #expect(try await Self.search("issom%olt").rows.isEmpty)
        #expect(try await Self.search("ssom\\").rows.isEmpty)
        // As an escape, an unescaped backslash would make `\f` a plain `f` and find Half_Price Relic.
        #expect(try await Self.search("al\\f_p").rows.isEmpty)
        let page = try await Self.search("f_p")
        #expect(Self.names(page) == ["Half_Price Relic"])
        #expect(page.substringOnlyCount == 1)
    }

    @Test func setAndRarityMustBeSatisfiedByTheSamePrint() async throws {
        // qxa has only a common; the rare is in qxb.
        #expect(try await Self.search("lissom", CatalogSearchFilters(setCode: "qxa", rarities: ["rare"])).rows.isEmpty)
        let page = try await Self.search("lissom", CatalogSearchFilters(setCode: "qxb", rarities: ["rare"]))
        #expect(page.rows.map(\.representativePrintID) == [F.lissomBoltQxb])
        let upper = try await Self.search("lissom", CatalogSearchFilters(setCode: "QXA", rarities: ["common", "rare"]))
        #expect(upper.rows.map(\.representativePrintID) == [F.lissomBoltQxa])
    }

    @Test func colorlessAloneFindsOnlyTheColorlessCard() async throws {
        #expect(Self.names(try await Self.search("", CatalogSearchFilters(colors: ["C"]))) == ["Hollow Idol"])
        #expect(try await Self.search("", CatalogSearchFilters(colors: ["C", "R"])).rows.isEmpty)
        #expect(try await Self.search("hollow", CatalogSearchFilters(colors: ["C", "R"])).rows.isEmpty)
    }

    @Test func everySelectedColorMustBeInTheIdentity() async throws {
        #expect(Self.names(try await Self.search("", CatalogSearchFilters(colors: ["R"]))) == ["Cinder Imp", "Ember Wolf"])
        #expect(Self.names(try await Self.search("", CatalogSearchFilters(colors: ["R", "G"]))) == ["Ember Wolf"])
    }

    @Test func aTypeFilterMatchesACaseInsensitiveSubstringOfTheTypeLine() async throws {
        let creatures = ["Cinder Imp", "Ember Wolf", "Hollow Idol", "Murk Galewalker", "Thessa, Grove Elder"]
        #expect(Self.names(try await Self.search("", CatalogSearchFilters(types: ["creat"]))) == creatures)
        #expect(Self.names(try await Self.search("", CatalogSearchFilters(types: ["CREAT"]))) == creatures)
        // Any selected type matches.
        #expect(Self.names(try await Self.search("", CatalogSearchFilters(types: ["imp", "druid"])))
            == ["Cinder Imp", "Thessa, Grove Elder"])
        // A type is text, not a pattern.
        #expect(try await Self.search("", CatalogSearchFilters(types: ["cr_ature"])).rows.isEmpty)
    }

    @Test func aTextHoldingANulMatchesNothing() async throws {
        // SQLite's LIKE stops at a NUL, so the substring pattern would match every name.
        #expect(try await Self.search("bolt\u{0}").rows.isEmpty)
        #expect(try await Self.search("li\u{0}bo").rows.isEmpty)
        #expect(try await Self.search("\u{0}\u{0}\u{0}").rows.isEmpty)
        // Not the idle text, so the filters do not browse.
        #expect(try await Self.search("\u{0}", CatalogSearchFilters(colors: ["R"])).rows.isEmpty)
    }

    @Test func eachSpecialPrintRuleExcludesACardWithNoOtherPrint() async throws {
        // A print in a memorabilia set.
        #expect(try await Self.search("keepsake").rows.isEmpty)
        // A print with layout art_series in an ordinary expansion.
        #expect(try await Self.search("sketch phantom").rows.isEmpty)
        // A token-layout print is special only when its card's type line, text, and mana cost are blank.
        let gizmo = try await Self.search("gizmo")
        #expect(Self.names(gizmo) == ["Gizmo Whelp"])
        #expect(gizmo.rows.map(\.representativePrintID) == [UUID(uuidString: "4c000000-0000-4000-8000-000000000191")!])
        let black = try await Self.search("", CatalogSearchFilters(colors: ["B"]))
        #expect(Self.names(black) == ["Alpha // Beta", "Gizmo Whelp", "Zarnbolt"])
    }

    @Test func aCardWithOnlySpecialPrintsNeverAppears() async throws {
        #expect(try await Self.search("gallery").rows.isEmpty)
        #expect(try await Self.search("gallery study").rows.isEmpty)
        #expect(try await Self.search("spark token").rows.isEmpty)
        let browse = try await Self.search("", CatalogSearchFilters(rarities: ["special", "common"]), limit: 500)
        #expect(!browse.rows.contains { $0.oracleID == F.galleryStudy || $0.oracleID == F.sparkToken })
    }

    @Test func theRepresentativePrintSatisfiesTheFiltersAndPrefersAReleasedPrint() async throws {
        // Released prints first: the 2099 common is newer but not yet released.
        let all = try await Self.search("lissom bolt")
        #expect(all.rows.map(\.representativePrintID) == [F.lissomBoltQxb])
        let commons = try await Self.search("lissom bolt", CatalogSearchFilters(rarities: ["common"]))
        #expect(commons.rows.map(\.representativePrintID) == [F.lissomBoltQxa])
        let qxbCommons = try await Self.search("lissom bolt", CatalogSearchFilters(setCode: "qxb", rarities: ["common"]))
        #expect(qxbCommons.rows.map(\.representativePrintID) == [F.lissomBoltPreview])
        // A special print never represents a card, though it is newer.
        let idol = try await Self.search("hollow idol")
        #expect(idol.rows.map(\.representativePrintID) == [F.hollowIdolM10])
        #expect(idol.rows.map(\.printCount) == [2])
        #expect(try await Self.search("hollow idol", CatalogSearchFilters(setCode: "aqx")).rows.isEmpty)
    }

    @Test func pagesHold50RowsThenTheRest() async throws {
        let fixture = try SearchFixture()
        let search = CatalogSearch(catalog: fixture.catalog)
        let first = try await search.search(text: "pebble", filters: CatalogSearchFilters())
        #expect(first.rows.count == 50)
        #expect(first.hasMore)
        #expect(first.rows.first?.name == "Pebble 01")
        #expect(first.rows.last?.name == "Pebble 50")
        let second = try await search.search(text: "pebble", filters: CatalogSearchFilters(), offset: 50)
        #expect(Self.names(second) == (51...60).map { "Pebble \($0)" })
        #expect(second.hasMore == false)
        let small = try await search.search(text: "pebble", filters: CatalogSearchFilters(), limit: 10, offset: 50)
        #expect(small.rows.count == 10)
        #expect(small.hasMore == false)
    }

    @Test func browseWithAFilterAndNoTextListsInNameOrder() async throws {
        let page = try await Self.search("", CatalogSearchFilters(colors: ["W"]), limit: 100)
        let expected = F.cards
            .filter { $0.identity.contains("W") }
            .map(\.name)
            .sorted { $0.utf8.lexicographicallyPrecedes($1.utf8) }
        #expect(page.rows.count == 63)
        #expect(Self.names(page) == expected)
    }

    @Test func noTextAndNoFilterIsTheIdleStateWithNoRows() async throws {
        let page = try await Self.search("   ")
        #expect(page == CatalogSearchPage(rows: [], hasMore: false, substringOnlyCount: 0))
    }

    @Test func filterCountCountsEachSelectedValue() {
        #expect(CatalogSearchFilters().count == 0)
        #expect(CatalogSearchFilters(setCode: "qxa", rarities: ["common", "rare"], colors: ["R"], types: ["Creature"]).count == 5)
    }

    @Test func theSetFilterLowerCasesByTheWebsTable() throws {
        // U+A7CE: the system's case data lower-cases it (to U+A7CF); the web's table does not.
        let code = "QX\u{A7CE}"
        let statement = try #require(CatalogSearch.statement(
            query: SearchQuery(""), filters: CatalogSearchFilters(setCode: code), today: "2026-12-15", limit: 51, offset: 0))
        #expect(statement.arguments == StatementArguments([
            "whitespace": CatalogSearch.whitespace, "today": "2026-12-15", "limit": 51, "offset": 0, "set": TextCase.lower(code),
        ]))
        #expect(TextCase.lower(code) == "qx\u{A7CE}")
    }

    @Test func theStoreLowerCasesSetCodesByTheWebsTable() async throws {
        let fixture = try SearchFixture()
        #expect("QX\u{A7CE}".lowercased() != "qx\u{A7CE}")              // the system's data differs here
        #expect(try await fixture.catalog.set(code: "QX\u{A7CE}")?.name == "Invented Case Set")
        #expect(CatalogStore.setCodeKey("QX\u{A7CE}") == TextCase.lower("QX\u{A7CE}"))
        #expect(try await fixture.catalog.catalogPrints(setCode: "QXA", collectorNumber: "12").count == 1)
    }
}
