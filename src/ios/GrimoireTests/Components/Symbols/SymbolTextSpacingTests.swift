// Words in symbol text sit as far apart as in plain text (change improve-ios-card-detail,
// Decision 3): a line with no symbol is as wide as one `Text` of it, within a pixel per word
// (each word is its own pixel-rounded `Text`), and only a symbol has a hair's space beside it.
import GrimoireData
import SwiftUI
import Testing
import UIKit

@testable import Grimoire

@MainActor
struct SymbolTextSpacingTests {
    static let pixel = 1 / UITraitCollection.current.displayScale

    private func width(_ view: some View) -> CGFloat {
        let controller = UIHostingController(rootView: view.font(.typeBody).fixedSize())
        controller.traitOverrides.preferredContentSizeCategory = .large
        return controller.sizeThatFits(
            in: CGSize(width: CGFloat.greatestFiniteMagnitude, height: .greatestFiniteMagnitude)).width
    }

    private func table() async throws -> CatalogSymbolTable {
        try await CatalogSearch(catalog: .bundled()).symbolTable()
    }

    @Test(arguments: ["This creature deals 1 damage to any", "Invented: deal 3 damage to any target."])
    func aLineWithNoSymbolIsAsWideAsPlainText(line: String) async throws {
        let plain = width(Text(line))
        let flowed = width(SymbolText(line, table: try await table()))
        let words = CGFloat(line.split(separator: " ").count)
        #expect(plain > 100)
        #expect(abs(flowed - plain) <= words * Self.pixel, "\(flowed) points against \(plain) as plain text")
    }

    @Test func aCostIsItsSymbolsAndAHairBetween() async throws {
        let table = try await table()
        let symbols = width(SymbolImage("{2}", table: table)) + width(SymbolImage("{R}", table: table))
        let cost = width(SymbolText("{2}{R}", table: table))
        #expect(abs(cost - symbols - Spacing.hair) <= Self.pixel, "\(cost) points for symbols of \(symbols)")
    }

    @Test func onlyASymbolHasASpaceBesideIt() async throws {
        let symbol = try #require(try await table().segments("{R}").first)
        let word = SymbolSegment.text("word ")
        #expect(SymbolText.gaps([symbol, word, word, symbol, symbol])
            == [Spacing.hair, 0, Spacing.hair, Spacing.hair])
        #expect(SymbolText.gaps([word]).isEmpty)
        #expect(SymbolText.gaps([]).isEmpty)
    }
}
