// One card symbol (change add-ios-symbol-and-print-images, Decisions 3 and 4): the bundled
// vector image, as tall as its text style's point size at the reader's text size and as wide as
// its own proportions make it, in Scryfall's own colours. A symbol drawn only in dark colours is a
// template image (`pnpm ios:symbols` decides) and takes the strong text colour, so it reads in
// light and dark mode. A listed symbol whose image is not in the bundle shows the capsule with its
// text that change add-ios-catalog-and-collection drew; text the table does not list stays as
// written. Nothing is requested over the network.
import GrimoireData
import SwiftUI
import UIKit

/// How one symbol is drawn: its bundled image, or the capsule holding its text without braces.
enum SymbolRendering: Equatable {
    case image(String)
    case capsule(String)
}

struct SymbolImage: View {
    let symbol: String
    let table: CatalogSymbolTable
    let textStyle: UIFont.TextStyle

    @Environment(\.dynamicTypeSize) private var dynamicTypeSize

    /// `symbol` is braced, as the catalog lists it: `{R}`.
    init(_ symbol: String, table: CatalogSymbolTable, textStyle: UIFont.TextStyle = .body) {
        self.symbol = symbol
        self.table = table
        self.textStyle = textStyle
    }

    /// The colour of a template card symbol, one drawn only in dark colours; an image that keeps
    /// its own colours ignores it.
    static let templateTint = Color.grimoire.textStrong

    /// The text style's point size at `dynamicTypeSize`: the height of a symbol in that text.
    static func height(textStyle: UIFont.TextStyle, dynamicTypeSize: DynamicTypeSize) -> CGFloat {
        let traits = UITraitCollection(preferredContentSizeCategory: UIContentSizeCategory(dynamicTypeSize))
        return UIFont.preferredFont(forTextStyle: textStyle, compatibleWith: traits).pointSize
    }

    /// `.image` when the symbol has an image name and `bundle` holds it, else `.capsule`.
    static func rendering(_ symbol: CardSymbol, bundle: Bundle = .main) -> SymbolRendering {
        if let name = symbol.imageName, UIImage(named: name, in: bundle, compatibleWith: nil) != nil {
            return .image(name)
        }
        var text = Substring(symbol.symbol)
        if text.hasPrefix("{"), text.hasSuffix("}"), text.count >= 2 {
            text = text.dropFirst().dropLast()
        }
        return .capsule(String(text))
    }

    var body: some View {
        if let listed = table.symbol(symbol) {
            switch Self.rendering(listed) {
            case .image(let name):
                Image(name)
                    .resizable()
                    .aspectRatio(contentMode: .fit)
                    .frame(height: Self.height(textStyle: textStyle, dynamicTypeSize: dynamicTypeSize))
                    .foregroundStyle(Self.templateTint)
                    .accessibilityLabel(listed.english)
            case .capsule(let text):
                Text(text)
                    .font(.typeCaption.weight(.semibold))
                    .foregroundStyle(Color.grimoire.textStrong)
                    .padding(.horizontal, Spacing.xxs)
                    .background(Capsule().fill(Color.grimoire.surfaceSunken))
                    .overlay(Capsule().strokeBorder(Color.grimoire.border))
                    .accessibilityLabel(listed.english)
            }
        } else {
            Text(symbol)
        }
    }
}
