// The web's type tokens mapped to Dynamic Type text styles (design, Decision 10 and Global
// Constraints, "Type Mapping"), so the reader's text size setting works everywhere. Display
// headings use the system serif at medium weight, as the web's h1 and h2 use --font-serif at
// --weight-display; other text uses the system font.
import SwiftUI
import UIKit

extension Font {
    /// --type-title, --type-hero
    static let typeTitle: Font = .system(.largeTitle, design: .serif, weight: .medium)
    /// --type-heading
    static let typeHeading: Font = .system(.title2, design: .serif, weight: .medium)
    /// --type-stat
    static let typeStat: Font = .system(.title, weight: .bold).monospacedDigit()
    /// --type-lg, --type-md
    static let typeHeadline: Font = .headline
    /// --type-base, --type-lede
    static let typeBody: Font = .body
    /// --type-sm
    static let typeSmall: Font = .subheadline
    /// --type-xs
    static let typeCaption: Font = .caption
    /// --type-micro
    static let typeMicro: Font = .caption2
}

/// Screen titles are display headings: the navigation bar's large and inline titles take the
/// system serif at medium weight, as `Font.typeTitle` and `Font.typeHeading` do, scaled with
/// the reader's text size. Set once at app start, before any navigation bar exists.
enum NavigationTitleStyle {
    @MainActor
    static func apply() {
        let appearance = UINavigationBar.appearance()
        appearance.largeTitleTextAttributes = [.font: serif(.largeTitle)]
        appearance.titleTextAttributes = [.font: serif(.headline)]
    }

    /// The system serif at medium weight for `style`, at the default text size, scaled by
    /// UIFontMetrics so it follows Dynamic Type.
    private static func serif(_ style: UIFont.TextStyle) -> UIFont {
        let base = UIFontDescriptor.preferredFontDescriptor(
            withTextStyle: style, compatibleWith: UITraitCollection(preferredContentSizeCategory: .large))
        let descriptor = (base.withDesign(.serif) ?? base)
            .addingAttributes([.traits: [UIFontDescriptor.TraitKey.weight: UIFont.Weight.medium.rawValue]])
        return UIFontMetrics(forTextStyle: style).scaledFont(for: UIFont(descriptor: descriptor, size: 0))
    }
}
