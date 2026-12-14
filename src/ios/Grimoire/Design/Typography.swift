// The web's type tokens mapped to Dynamic Type text styles (design, Decision 10 and Global
// Constraints, "Type Mapping"), so the reader's text size setting works everywhere. Display
// headings use the system serif at medium weight, as the web's h1 and h2 use --font-serif at
// --weight-display; other text uses the system font.
import SwiftUI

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
