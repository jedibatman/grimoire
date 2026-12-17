// A set's symbol (change add-ios-symbol-and-print-images, Decisions 4 and 6): the web's
// SetBadge on the phone, a 32-point square on the set badge colour with a border, holding the
// set's bundled image at 70% of the box, tinted in the badge's text colour. Without an image it
// shows the upper-cased set code. It is decorative: the row's text beside it names the set.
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

    init(setCode: String, table: CatalogSymbolTable) {
        self.setCode = setCode
        self.table = table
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
