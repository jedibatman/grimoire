// Card detail's text (change improve-ios-card-detail, Decisions 4 and 5): the name and mana cost
// in a row, the type line, the Oracle text in a panel, and the artist. A card with more than one
// face has its full name as the heading, then a row, type line, and panel for each face.
import GrimoireData
import SwiftUI

struct CardTextSection: View {
    private let card: CatalogCard
    private let faces: [CardDetailModel.Face]
    private let table: CatalogSymbolTable
    private let artist: String?

    init(card: CatalogCard, faces: [CardDetailModel.Face], table: CatalogSymbolTable, artist: String?) {
        self.card = card
        self.faces = faces
        self.table = table
        self.artist = artist.flatMap { $0.allSatisfy(\.isWhitespace) ? nil : $0 }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: Spacing.md) {
            if faces.count > 1 {
                Text(card.name)
                    .font(.typeHeading)
                    .foregroundStyle(Color.grimoire.textStrong)
                    .accessibilityAddTraits(.isHeader)
            }
            ForEach(faces.indices, id: \.self) { index in
                face(faces[index])
            }
            if let artist {
                Label(artist, systemImage: "paintbrush.pointed")
                    .font(.typeSmall)
                    .foregroundStyle(Color.grimoire.muted)
                    .accessibilityIdentifier("artist")
            }
        }
    }

    private func face(_ face: CardDetailModel.Face) -> some View {
        VStack(alignment: .leading, spacing: Spacing.xs) {
            CardNameRow(name: face.name, manaCost: face.manaCost, table: table, isCardName: faces.count == 1)
            if let typeLine = face.typeLine, !typeLine.isEmpty {
                Text(typeLine)
                    .font(.typeSmall)
                    .foregroundStyle(Color.grimoire.muted)
                    .accessibilityIdentifier("type line")
            }
            if let oracleText = face.oracleText {
                SymbolText(oracleText, table: table, textStyle: .body)
                    .font(.typeBody)
                    .foregroundStyle(Color.grimoire.text)
                    .accessibilityIdentifier("oracle text")
                    .surfacePanel()
            }
        }
    }
}
