// Mana symbols (change add-ios-catalog-and-collection, Decision 5): each brace symbol the
// catalog's symbol list holds becomes a capsule with the symbol's text and its English label;
// any other text, an unknown symbol included, stays as written.
import Testing

@testable import Grimoire

struct ManaSymbolsTextTests {
    static let symbols = ["{2}": "two generic mana", "{R}": "one red mana", "{T}": "tap this permanent", "{W/U}": "one white or blue mana"]

    @Test func aManaCostGivesOneSegmentPerSymbolWithItsLabel() {
        #expect(ManaSymbolsText.segments("{2}{R}", symbols: Self.symbols) == [
            .symbol("2", label: "two generic mana"),
            .symbol("R", label: "one red mana"),
        ])
    }

    @Test func anUnknownSymbolKeepsItsOwnText() {
        #expect(ManaSymbolsText.segments("{Q}", symbols: Self.symbols) == [.text("{Q}")])
        #expect(ManaSymbolsText.segments("a{Q}b{R}", symbols: Self.symbols) == [
            .text("a{Q}b"), .symbol("R", label: "one red mana"),
        ])
    }

    @Test func textAroundSymbolsIsKept() {
        #expect(ManaSymbolsText.segments("{T}: Add {R}.", symbols: Self.symbols) == [
            .symbol("T", label: "tap this permanent"), .text(": Add "), .symbol("R", label: "one red mana"), .text("."),
        ])
        #expect(ManaSymbolsText.segments("{W/U}", symbols: Self.symbols) == [.symbol("W/U", label: "one white or blue mana")])
    }

    @Test func anUnclosedBraceIsText() {
        #expect(ManaSymbolsText.segments("{2", symbols: Self.symbols) == [.text("{2")])
        #expect(ManaSymbolsText.segments("", symbols: Self.symbols) == [])
    }

    @Test func theSpokenTextReadsEachSymbolsLabel() {
        #expect(ManaSymbolsText.spokenText(ManaSymbolsText.segments("{T}: Add {R}.", symbols: Self.symbols))
            == "tap this permanent: Add one red mana.")
        #expect(ManaSymbolsText.spokenText(ManaSymbolsText.segments("{2}{R}", symbols: Self.symbols))
            == "two generic mana, one red mana")
    }
}
