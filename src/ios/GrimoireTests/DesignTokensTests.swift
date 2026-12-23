// The generated design tokens and the hand-written type mapping (design, Decision 10 and
// Interfaces, "Design Tokens"). These tests run inside the built app, so the colours come
// from its asset catalog.
import SwiftUI
import Testing
import UIKit

@testable import Grimoire

struct DesignTokensTests {
    private static let paletteNames = [
        "bg", "surface", "surfaceRaised", "surfaceSunken", "border", "controlBorder",
        "text", "textStrong", "muted", "accent", "accentStrong", "onAccent", "link", "linkHover", "focus",
        "danger", "dangerText", "success", "successText", "warning", "warningText", "info",
        "setBadgeBg", "setBadgeText", "rarityUncommon", "rarityRare", "rarityMythic",
        "brandMarkBorder", "shadow", "backdrop",
        "scanBoxTracking", "scanBoxReady",
    ]

    /// `#rrggbb` of a colour resolved in the given appearance.
    private func hex(_ color: Color, _ style: UIUserInterfaceStyle) -> String {
        let resolved = UIColor(color).resolvedColor(with: UITraitCollection(userInterfaceStyle: style))
        var red: CGFloat = 0, green: CGFloat = 0, blue: CGFloat = 0, alpha: CGFloat = 0
        resolved.getRed(&red, green: &green, blue: &blue, alpha: &alpha)
        return "#" + [red, green, blue].map { String(format: "%02x", Int(($0 * 255).rounded())) }.joined()
    }

    @Test func backgroundResolvesPerAppearance() {
        #expect(hex(Color.grimoire.bg, .light) == "#f7f4ee")
        #expect(hex(Color.grimoire.bg, .dark) == "#18161f")
    }

    @Test func scannerColoursMatchInBothAppearances() {
        #expect(hex(Color.grimoire.scanBoxTracking, .light) == "#eeeaf5")
        #expect(hex(Color.grimoire.scanBoxTracking, .dark) == "#eeeaf5")
        #expect(hex(Color.grimoire.scanBoxReady, .light) == "#dfb467")
        #expect(hex(Color.grimoire.scanBoxReady, .dark) == "#dfb467")
    }

    /// The WCAG contrast ratio of two `#rrggbb` colours.
    private func contrast(_ first: String, _ second: String) -> Double {
        func luminance(_ hex: String) -> Double {
            let value = Int(hex.dropFirst(), radix: 16) ?? 0
            let linear = [16, 8, 0].map { shift -> Double in
                let channel = Double((value >> shift) & 0xff) / 255
                return channel <= 0.04045 ? channel / 12.92 : pow((channel + 0.055) / 1.055, 2.4)
            }
            return 0.2126 * linear[0] + 0.7152 * linear[1] + 0.0722 * linear[2]
        }
        let pair = [luminance(first), luminance(second)].sorted()
        return (pair[1] + 0.05) / (pair[0] + 0.05)
    }

    @Test(arguments: [("rarityUncommon", "#6b7887"), ("rarityRare", "#9c7b2e"), ("rarityMythic", "#d1541c")])
    func rarityTintsAreTheSameInEveryAppearanceAndStandOutOnTheSetBadge(_ name: String, _ value: String) throws {
        let tint = Color(uiColor: try #require(UIColor(named: "Grimoire/\(name)", in: .main, compatibleWith: nil)))
        for style in [UIUserInterfaceStyle.light, .dark] {
            #expect(hex(tint, style) == value)
            #expect(contrast(hex(tint, style), hex(Color.grimoire.setBadgeBg, style)) >= 3)
        }
    }

    @Test(arguments: paletteNames)
    func paletteColourIsInTheAssetCatalog(_ name: String) {
        #expect(UIColor(named: "Grimoire/\(name)", in: .main, compatibleWith: nil) != nil)
    }

    @Test func constantsHaveTheDesignsValues() {
        #expect(Motion.fast == .easeOut(duration: 0.15))
        #expect([Spacing.hair, Spacing.xxs, Spacing.xs, Spacing.sm, Spacing.md] == [2, 4, 6, 8, 12])
        #expect([Spacing.lg, Spacing.xl, Spacing.xxl, Spacing.section, Spacing.sectionLg] == [16, 20, 24, 32, 40])
        #expect([Padding.panel, Padding.overlay, Padding.hero, Padding.page] == [16, 20, 24, 40])
        #expect([Radius.xs, Radius.sm, Radius.md, Radius.lg, Radius.card] == [6, 7, 9, 12, 14])
        #expect([Size.stripeWidth, Size.focusWidth, Size.controlHeight, Size.bottomBarHeight] == [5, 3, 44, 56])
        #expect([Elevation.overlay.y, Elevation.overlay.radius, Elevation.popover.y, Elevation.popover.radius] == [20, 28, 12, 16])
    }

    @Test @MainActor func navigationTitlesUseTheSystemFontAtSemiboldWeight() throws {
        // Screen titles are display headings (change refresh-look-and-feel, Decision 1): the
        // navigation bar's large and inline titles take the system font, as Font.typeTitle does.
        NavigationTitleStyle.apply()
        let systemFamily = UIFont.systemFont(ofSize: 17).familyName
        let serif = try #require(UIFontDescriptor.preferredFontDescriptor(withTextStyle: .largeTitle).withDesign(.serif))
        let serifFamily = UIFont(descriptor: serif, size: 0).familyName
        let appearance = UINavigationBar.appearance()
        for attributes in [appearance.largeTitleTextAttributes, appearance.titleTextAttributes] {
            let font = try #require(attributes?[.font] as? UIFont)
            #expect(font.familyName == systemFamily)
            #expect(font.familyName != serifFamily)
            let traits = font.fontDescriptor.object(forKey: .traits) as? [UIFontDescriptor.TraitKey: Any]
            let weight = try #require(traits?[.weight] as? CGFloat)
            #expect(abs(weight - UIFont.Weight.semibold.rawValue) < 0.01)
        }
        let largeTitle = try #require(appearance.largeTitleTextAttributes?[.font] as? UIFont)
        #expect(largeTitle.pointSize == UIFont.preferredFont(forTextStyle: .largeTitle).pointSize)
        #expect(largeTitle.fontName == UIFont.systemFont(ofSize: largeTitle.pointSize, weight: .semibold).fontName)
        let inlineTitle = try #require(appearance.titleTextAttributes?[.font] as? UIFont)
        #expect(inlineTitle.pointSize == UIFont.preferredFont(forTextStyle: .headline).pointSize)
    }

    @Test(arguments: [UIFont.TextStyle.largeTitle, .headline])
    func navigationTitlesGrowWithTheTextSize(style: UIFont.TextStyle) {
        let standard = UITraitCollection(preferredContentSizeCategory: .large)
        let largest = UITraitCollection(preferredContentSizeCategory: .accessibilityExtraExtraExtraLarge)
        let size = NavigationTitleStyle.titleFont(style, compatibleWith: standard).pointSize
        #expect(size == UIFont.preferredFont(forTextStyle: style, compatibleWith: standard).pointSize)
        #expect(NavigationTitleStyle.titleFont(style, compatibleWith: largest).pointSize > size)
    }

    @Test func typeFollowsTheTypeMapping() {
        #expect(Font.typeTitle == .system(.largeTitle, design: .default, weight: .semibold))
        #expect(Font.typeHeading == .system(.title2, design: .default, weight: .semibold))
        #expect(Font.typeTitle != .system(.largeTitle, design: .serif, weight: .medium))
        #expect(Font.typeHeading != .system(.title2, design: .serif, weight: .medium))
        #expect(Font.typeStat == .system(.title, weight: .bold).monospacedDigit())
        #expect(Font.typeHeadline == .headline)
        #expect(Font.typeBody == .body)
        #expect(Font.typeSmall == .subheadline)
        #expect(Font.typeCaption == .caption)
        #expect(Font.typeMicro == .caption2)
    }
}
