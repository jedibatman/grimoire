// A card's or a face's name with its mana cost at the other end of the row, as a card prints
// them (change improve-ios-card-detail, Decision 5). The cost goes below the name when the whole
// name does not fit on one line beside it.
import GrimoireData
import SwiftUI

struct CardNameRow: View {
    private let name: String
    private let manaCost: String?
    private let table: CatalogSymbolTable
    private let isCardName: Bool

    /// `isCardName` sets the name as the screen's heading; a face's name is a line below one.
    init(name: String, manaCost: String?, table: CatalogSymbolTable, isCardName: Bool) {
        self.name = name
        self.manaCost = manaCost.flatMap { $0.allSatisfy(\.isWhitespace) ? nil : $0 }
        self.table = table
        self.isCardName = isCardName
    }

    var body: some View {
        if let manaCost {
            ViewThatFits(in: .horizontal) {
                HStack(alignment: .center, spacing: 0) {
                    nameText
                    Spacer(minLength: Spacing.md)
                    cost(manaCost)
                }
                VStack(alignment: .leading, spacing: Spacing.xs) {
                    nameText
                    cost(manaCost)
                }
            }
        } else {
            nameText
        }
    }

    private var nameText: some View {
        Text(name)
            .font(isCardName ? .typeHeading : .typeHeadline)
            .foregroundStyle(Color.grimoire.textStrong)
            .accessibilityAddTraits(isCardName ? .isHeader : [])
            .accessibilityIdentifier(isCardName ? "card name" : "face name")
    }

    private func cost(_ manaCost: String) -> some View {
        SymbolText(manaCost, table: table, textStyle: isCardName ? .title2 : .headline)
            .font(isCardName ? .typeHeading : .typeHeadline)
            .accessibilityIdentifier("mana cost")
    }
}
