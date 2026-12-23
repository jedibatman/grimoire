// A set's symbol (change add-ios-symbol-and-print-images, Decisions 4 and 6): the web's
// SetBadge on the phone, a 32-point square on the set badge colour with a border, holding the
// set's bundled image at 70% of the box, tinted by the print's rarity (change
// refresh-look-and-feel, Decision 5). Without an image it shows the upper-cased set code in the
// badge's text colour. It is decorative: the row's text beside it names the set.
import GrimoireData
import SwiftUI
import UIKit

struct SetSymbol: View {
    /// The web's 2rem SetBadge, in points.
    static let side: CGFloat = 32
    /// The image's share of the box, as on the web.
    static let imageScale: CGFloat = 0.7

    let setCode: String
    let table: CatalogSymbolTable
    let rarity: String?

    init(setCode: String, table: CatalogSymbolTable, rarity: String?) {
        self.setCode = setCode
        self.table = table
        self.rarity = rarity
    }

    /// The symbol's colour for a print's rarity: a tint for uncommon, rare, and mythic, in any
    /// case, and the badge's text colour for every other rarity and none.
    static func tint(rarity: String?) -> Color {
        switch rarity.map(TextCase.lower) {
        case "uncommon": Color.grimoire.rarityUncommon
        case "rare": Color.grimoire.rarityRare
        case "mythic": Color.grimoire.rarityMythic
        default: Color.grimoire.setBadgeText
        }
    }

    /// The image name when `bundle` holds it; nil means the code fallback.
    static func imageName(setCode: String, table: CatalogSymbolTable, bundle: Bundle = .main) -> String? {
        guard let name = table.setImageName(for: setCode),
              UIImage(named: name, in: bundle, compatibleWith: nil) != nil
        else { return nil }
        return name
    }

    var body: some View {
        RoundedRectangle(cornerRadius: Radius.sm)
            .fill(Color.grimoire.setBadgeBg)
            .overlay(RoundedRectangle(cornerRadius: Radius.sm).strokeBorder(Color.grimoire.border))
            .overlay {
                // A decorative image, each piece hidden too: with `Image(_:)` the badge's image
                // kept its asset name as a label (task 5.5's UI test).
                if let name = Self.imageName(setCode: setCode, table: table) {
                    Image(decorative: name)
                        .renderingMode(.template)
                        .resizable()
                        .aspectRatio(contentMode: .fit)
                        .frame(width: Self.side * Self.imageScale, height: Self.side * Self.imageScale)
                        .foregroundStyle(Self.tint(rarity: rarity))
                        .accessibilityHidden(true)
                } else {
                    Text(TextCase.upper(setCode))
                        .font(.typeMicro)
                        .lineLimit(1)
                        .minimumScaleFactor(0.5)
                        .padding(Spacing.hair)
                        .accessibilityHidden(true)
                }
            }
            .foregroundStyle(Color.grimoire.setBadgeText)
            .frame(width: Self.side, height: Self.side)
            .accessibilityElement(children: .ignore)
            .accessibilityHidden(true)
    }
}
