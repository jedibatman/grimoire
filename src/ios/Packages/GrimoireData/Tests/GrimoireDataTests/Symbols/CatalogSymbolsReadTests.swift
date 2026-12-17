// Reading the symbol table (change add-ios-symbol-and-print-images, Decision 3): every row of
// `symbols` with its English text and image name, and every set whose icon link passes the
// image name rule; a set with no icon or a foreign one is left out.
import Testing
@testable import GrimoireData

struct CatalogSymbolsReadTests {
    @Test func theSymbolTableHoldsEverySymbolAndEverySetWithAnIcon() async throws {
        let fixture = try SearchFixture()
        let table = try await CatalogSearch(catalog: fixture.catalog).symbolTable()

        let red = CardSymbol(symbol: "{R}", english: "an invented red symbol", imageName: "CardSymbols/R")
        let green = CardSymbol(symbol: "{G}", english: "an invented green symbol", imageName: "CardSymbols/G")
        #expect(table.symbol("{R}") == red)
        #expect(table.symbol("{G}") == green)
        #expect(table.segments("{R}{G}") == [.symbol(red), .symbol(green)])

        #expect(table.setImageName(for: "m10") == "SetIcons/m10")
        #expect(table.setImageName(for: "QXA") == "SetIcons/qxa")
        #expect(table.setImageName(for: "tkx") == nil, "an http icon link is not an image")
        #expect(table.setImageName(for: "mmx") == nil, "a set with no icon has no image")

        #expect(table == CatalogSymbolTable(
            symbols: [red, green], setImageNames: ["m10": "SetIcons/m10", "qxa": "SetIcons/qxa"]))
    }
}
