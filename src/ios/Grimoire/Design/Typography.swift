// The web's type tokens mapped to Dynamic Type text styles (change add-ios-app-foundation,
// Decision 10 and Global Constraints, "Type Mapping"), so the reader's text size setting works
// everywhere. All text uses the system font; display headings take it at semibold weight, on
// the owner's choice (change refresh-look-and-feel, Decision 1).
import SwiftUI
import UIKit

extension Font {
    /// --type-title, --type-hero
    static let typeTitle: Font = .system(.largeTitle, design: .default, weight: .semibold)
    /// --type-heading
    static let typeHeading: Font = .system(.title2, design: .default, weight: .semibold)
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
/// system font at semibold weight, as `Font.typeTitle` and `Font.typeHeading` do, scaled with
/// the reader's text size. Set once at app start, before any navigation bar exists.
enum NavigationTitleStyle {
    @MainActor
    static func apply() {
        let appearance = UINavigationBar.appearance()
        appearance.largeTitleTextAttributes = [.font: titleFont(.largeTitle)]
        appearance.titleTextAttributes = [.font: titleFont(.headline)]
    }

    /// The system font at semibold weight for `style`, at the default text size, scaled by
    /// UIFontMetrics to the text size of `traits`, or the reader's when nil.
    static func titleFont(_ style: UIFont.TextStyle, compatibleWith traits: UITraitCollection? = nil) -> UIFont {
        let base = UIFontDescriptor.preferredFontDescriptor(
            withTextStyle: style, compatibleWith: UITraitCollection(preferredContentSizeCategory: .large))
        return UIFontMetrics(forTextStyle: style)
            .scaledFont(for: .systemFont(ofSize: base.pointSize, weight: .semibold), compatibleWith: traits)
    }
}
