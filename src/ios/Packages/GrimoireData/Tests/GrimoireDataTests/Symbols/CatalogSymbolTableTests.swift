// The symbol layer's text rule (change add-ios-symbol-and-print-images, Decision 3): each brace
// pair whose text, braces included, is a listed symbol becomes that symbol; any other text, an
// unknown symbol included, stays as written. The first five cases carry over the mana symbol
// view's tests from change add-ios-catalog-and-collection.
import Testing
@testable import GrimoireData

struct CatalogSymbolTableTests {
    static let two = CardSymbol(symbol: "{2}", english: "two generic mana", imageName: "CardSymbols/2")
    static let red = CardSymbol(symbol: "{R}", english: "one red mana", imageName: "CardSymbols/R")
    static let tap = CardSymbol(symbol: "{T}", english: "tap this permanent", imageName: "CardSymbols/T")
    static let whiteBlue = CardSymbol(symbol: "{W/U}", english: "one white or blue mana", imageName: "CardSymbols/WU")
    static let white = CardSymbol(symbol: "{W}", english: "one white mana", imageName: nil)
    static let table = CatalogSymbolTable(
        symbols: [two, red, tap, whiteBlue, white], setImageNames: ["m10": "SetIcons/m10", "lea": "SetIcons/lea"])

    @Test func aManaCostGivesOneSegmentPerSymbolWithItsLabel() {
        #expect(Self.table.segments("{2}{R}") == [.symbol(Self.two), .symbol(Self.red)])
    }

    @Test func anUnknownSymbolKeepsItsOwnText() {
        #expect(Self.table.segments("{Q}") == [.text("{Q}")])
        #expect(Self.table.segments("a{Q}b{R}") == [.text("a{Q}b"), .symbol(Self.red)])
    }

    @Test func textAroundSymbolsIsKept() {
        #expect(Self.table.segments("{T}: Add {R}.") == [
            .symbol(Self.tap), .text(": Add "), .symbol(Self.red), .text("."),
        ])
        #expect(Self.table.segments("{W/U}") == [.symbol(Self.whiteBlue)])
    }

    @Test func anUnclosedBraceIsText() {
        #expect(Self.table.segments("{2") == [.text("{2")])
        #expect(Self.table.segments("") == [])
    }

    @Test func theSpokenTextReadsEachSymbolsLabel() {
        #expect(CatalogSymbolTable.spokenText(Self.table.segments("{T}: Add {R}.")) == "tap this permanent: Add one red mana.")
        #expect(CatalogSymbolTable.spokenText(Self.table.segments("{2}{R}")) == "two generic mana, one red mana")
    }

    @Test func lineBreaksPassThroughUnchanged() {
        #expect(Self.table.segments("{T}: Add {R}.\nDraw a card.\n\n{2}") == [
            .symbol(Self.tap), .text(": Add "), .symbol(Self.red), .text(".\nDraw a card.\n\n"), .symbol(Self.two),
        ])
        #expect(Self.table.segments("{R}\n{R}") == [.symbol(Self.red), .text("\n"), .symbol(Self.red)])
        #expect(CatalogSymbolTable.spokenText(Self.table.segments("{T}: Add {R}.\nDraw a card."))
            == "tap this permanent: Add one red mana.\nDraw a card.")
    }

    @Test func aSymbolIsMatchedExactlySoALowerCaseLetterStaysText() {
        #expect(Self.table.segments("{w}") == [.text("{w}")])
        #expect(Self.table.segments("{W}{w}") == [.symbol(Self.white), .text("{w}")])
        #expect(Self.table.symbol("{w}") == nil)
    }

    @Test func aSymbolGivesItsEnglishAndImageName() {
        #expect(Self.table.symbol("{T}") == Self.tap)
        #expect(Self.table.symbol("{T}")?.english == "tap this permanent")
        #expect(Self.table.symbol("{T}")?.imageName == "CardSymbols/T")
        #expect(Self.table.symbol("{W}")?.imageName == nil)
        #expect(Self.table.symbol("T") == nil)
        #expect(Self.table.symbol("{Q}") == nil)
    }

    @Test func aSetCodeGivesItsImageNameInAnyCase() {
        #expect(Self.table.setImageName(for: "M10") == "SetIcons/m10")
        #expect(Self.table.setImageName(for: "m10") == "SetIcons/m10")
        #expect(Self.table.setImageName(for: "LeA") == "SetIcons/lea")
        #expect(Self.table.setImageName(for: "zzz") == nil)
        #expect(Self.table.setImageName(for: "") == nil)
        // U+A7CE: the case table leaves it as is, while Swift's `lowercased()` maps it to U+A7CF,
        // so only a lookup through `TextCase.lower` finds the key the catalog read wrote.
        let pharyngeal = "\u{A7CE}x1"
        #expect(TextCase.lower(pharyngeal) == pharyngeal)
        #expect(
            pharyngeal.lowercased() != pharyngeal,
            "Swift's lowercased() no longer changes U+A7CE, so this case no longer tells TextCase.lower from lowercased(); the case table may have been regenerated, so pick another code point the two disagree on")
        let table = CatalogSymbolTable(symbols: [], setImageNames: [TextCase.lower(pharyngeal): "SetIcons/x1"])
        #expect(table.setImageName(for: pharyngeal) == "SetIcons/x1")
        #expect(table.setImageName(for: "\u{A7CE}X1") == "SetIcons/x1")
    }

    @Test func theEmptyTableHoldsNoSymbolOrSet() {
        #expect(CatalogSymbolTable.empty.segments("{T}: Add {R}.") == [.text("{T}: Add {R}.")])
        #expect(CatalogSymbolTable.empty.symbol("{T}") == nil)
        #expect(CatalogSymbolTable.empty.setImageName(for: "m10") == nil)
        #expect(CatalogSymbolTable.empty == CatalogSymbolTable(symbols: [], setImageNames: [:]))
    }
}
