// Bundled symbol image names (change add-ios-symbol-and-print-images, Global Constraints,
// "Image Names"): the same rule `scripts/ios/symbol-images.mjs` names its images by.
import Testing
@testable import GrimoireData

struct SymbolImageNameTests {
    static let cardSymbols = "https://svgs.scryfall.io/card-symbols/"
    static let sets = "https://svgs.scryfall.io/sets/"

    @Test func aCardSymbolLinkGivesItsStemUnderCardSymbols() {
        #expect(SymbolImageName.cardSymbol(svgURI: Self.cardSymbols + "W.svg") == "CardSymbols/W")
        #expect(SymbolImageName.cardSymbol(svgURI: Self.cardSymbols + "WU.svg") == "CardSymbols/WU")
        #expect(SymbolImageName.cardSymbol(svgURI: Self.cardSymbols + "HALF.svg") == "CardSymbols/HALF")
        #expect(SymbolImageName.cardSymbol(svgURI: Self.cardSymbols + "1000000.svg") == "CardSymbols/1000000")
        #expect(SymbolImageName.cardSymbol(svgURI: Self.cardSymbols + "a_b-C.svg") == "CardSymbols/a_b-C")
        #expect(SymbolImageName.cardSymbol(svgURI: Self.cardSymbols + String(repeating: "x", count: 32) + ".svg")
            == "CardSymbols/" + String(repeating: "x", count: 32))
    }

    @Test func aSetIconLinkGivesItsStemUnderSetIconsWithOrWithoutAQuery() {
        #expect(SymbolImageName.setIcon(svgURI: Self.sets + "m10.svg?1796014800") == "SetIcons/m10")
        #expect(SymbolImageName.setIcon(svgURI: Self.sets + "m10.svg") == "SetIcons/m10")
        #expect(SymbolImageName.setIcon(svgURI: Self.sets + "all.svg?") == "SetIcons/all")
        #expect(SymbolImageName.setIcon(svgURI: Self.sets + "m10.svg?a/b.c?d") == "SetIcons/m10")
    }

    @Test func anyOtherCardSymbolLinkGivesNoName() {
        for uri in [
            "http://svgs.scryfall.io/card-symbols/W.svg",
            "https://svgs.example.com/card-symbols/W.svg",
            "https://svgs.scryfall.io.example.com/card-symbols/W.svg",
            "https://SVGS.scryfall.io/card-symbols/W.svg",
            "https://svgs.scryfall.io/sets/W.svg",
            "https://svgs.scryfall.io/card-symbols/x/W.svg",
            "https://svgs.scryfall.io/card-symbols/W.U.svg",
            "https://svgs.scryfall.io/card-symbols/W/U.svg",
            "https://svgs.scryfall.io/card-symbols/.svg",
            "https://svgs.scryfall.io/card-symbols/" + String(repeating: "x", count: 33) + ".svg",
            "https://svgs.scryfall.io/card-symbols/W.svg?1",
            "https://svgs.scryfall.io/card-symbols/W.svg#a",
            "https://svgs.scryfall.io/card-symbols/W.SVG",
            "https://svgs.scryfall.io/card-symbols/W.png",
            "https://svgs.scryfall.io/card-symbols/½.svg",
            "https://svgs.scryfall.io/card-symbols/W.svg\n",
            " https://svgs.scryfall.io/card-symbols/W.svg",
            "",
        ] {
            #expect(SymbolImageName.cardSymbol(svgURI: uri) == nil, "\(uri)")
        }
        #expect(SymbolImageName.cardSymbol(svgURI: nil) == nil)
    }

    @Test func anyOtherSetIconLinkGivesNoName() {
        for uri in [
            "http://svgs.scryfall.io/sets/m10.svg?1",
            "https://svgs.example.com/sets/m10.svg?1",
            "https://svgs.scryfall.io/card-symbols/m10.svg?1",
            "https://svgs.scryfall.io/sets/x/m10.svg?1",
            "https://svgs.scryfall.io/sets/m.10.svg?1",
            "https://svgs.scryfall.io/sets/" + String(repeating: "x", count: 33) + ".svg?1",
            "https://svgs.scryfall.io/sets/m10.svg#a",
            "https://svgs.scryfall.io/sets/m10.svgz",
            "https://svgs.scryfall.io/sets/m10?1",
            "",
        ] {
            #expect(SymbolImageName.setIcon(svgURI: uri) == nil, "\(uri)")
        }
        #expect(SymbolImageName.setIcon(svgURI: nil) == nil)
    }
}
