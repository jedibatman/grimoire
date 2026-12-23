// The symbol views (change add-ios-symbol-and-print-images, Decision 4): an inline symbol is as
// tall as its text style's point size at the reader's text size; a listed symbol draws its
// bundled image, or the capsule with its text when the bundle lacks it or it has no image name;
// a set shows its bundled image, or its code when it has none. The spoken label and the set
// symbol's hiding from VoiceOver are checked by the UI test (task 5.5).
import GrimoireData
import SwiftUI
import Testing
import UIKit

@testable import Grimoire

@MainActor
struct SymbolViewsTests {
    static let table = CatalogSymbolTable(
        symbols: [CardSymbol(symbol: "{R}", english: "one red mana", imageName: "CardSymbols/R")],
        setImageNames: ["m10": "SetIcons/m10", "zzz": "SetIcons/zzz"])

    @Test(arguments: [
        (UIFont.TextStyle.body, DynamicTypeSize.large, UIContentSizeCategory.large),
        (.body, .accessibility3, .accessibilityExtraLarge),
        (.subheadline, .large, .large),
        (.subheadline, .accessibility3, .accessibilityExtraLarge),
    ])
    func aSymbolIsAsTallAsItsTextStylesPointSize(
        textStyle: UIFont.TextStyle, dynamicTypeSize: DynamicTypeSize, category: UIContentSizeCategory
    ) {
        let expected = UIFont.preferredFont(
            forTextStyle: textStyle, compatibleWith: UITraitCollection(preferredContentSizeCategory: category)).pointSize
        #expect(SymbolImage.height(textStyle: textStyle, dynamicTypeSize: dynamicTypeSize) == expected)
    }

    @Test func theTextSizeChangesTheHeight() {
        #expect(SymbolImage.height(textStyle: .body, dynamicTypeSize: .accessibility3)
            > SymbolImage.height(textStyle: .body, dynamicTypeSize: .large))
    }

    @Test func aSymbolDrawsItsBundledImage() throws {
        let red = try #require(Self.table.symbol("{R}"))
        #expect(SymbolImage.rendering(red) == .image("CardSymbols/R"))
    }

    /// A symbol drawn only in dark colours is a template image tinted with the strong text
    /// colour; a coloured symbol keeps its own colours.
    @Test func aDarkOnlySymbolIsTintedWithTheStrongTextColour() throws {
        #expect(SymbolImage.templateTint == Color.grimoire.textStrong)
        #expect(try #require(UIImage(named: "CardSymbols/D", in: .main, compatibleWith: nil)).renderingMode == .alwaysTemplate)
        #expect(try #require(UIImage(named: "CardSymbols/R", in: .main, compatibleWith: nil)).renderingMode == .alwaysOriginal)
    }

    @Test func aSymbolWhoseImageTheBundleLacksIsACapsule() {
        let missing = CardSymbol(symbol: "{R}", english: "one red mana", imageName: "CardSymbols/NotBundled")
        #expect(SymbolImage.rendering(missing) == .capsule("R"))
    }

    @Test func aSymbolWithNoImageNameIsACapsule() {
        let unnamed = CardSymbol(symbol: "{W/U}", english: "one white or blue mana", imageName: nil)
        #expect(SymbolImage.rendering(unnamed) == .capsule("W/U"))
    }

    @Test func aSetShowsItsBundledImageInAnyCase() {
        #expect(SetSymbol.imageName(setCode: "M10", table: Self.table) == "SetIcons/m10")
        #expect(SetSymbol.imageName(setCode: "m10", table: Self.table) == "SetIcons/m10")
    }

    @Test func anUnknownSetOrOneTheBundleLacksShowsItsCode() {
        #expect(SetSymbol.imageName(setCode: "qqq", table: Self.table) == nil)
        #expect(SetSymbol.imageName(setCode: "zzz", table: Self.table) == nil)
        #expect(SetSymbol.imageName(setCode: "m10", table: .empty) == nil)
    }

    @Test func aSetSymbolsTintFollowsTheRarityInAnyCase() {
        #expect(SetSymbol.tint(rarity: "uncommon") == Color.grimoire.rarityUncommon)
        #expect(SetSymbol.tint(rarity: "rare") == Color.grimoire.rarityRare)
        #expect(SetSymbol.tint(rarity: "RARE") == Color.grimoire.rarityRare)
        #expect(SetSymbol.tint(rarity: "mythic") == Color.grimoire.rarityMythic)
        for plain in ["common", "special", "bonus", "", "epic", nil] {
            #expect(SetSymbol.tint(rarity: plain) == Color.grimoire.setBadgeText, "\(plain ?? "nil")")
        }
    }
}
