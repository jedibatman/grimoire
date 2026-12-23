// Card detail's Legality section (change improve-ios-card-detail, Decision 2): the web's formats
// with the card's status in each and the catalog data's date, or why they are not shown.
import GrimoireData
import SwiftUI

struct CardLegalityView: View {
    private let section: CardDetailModel.LegalitySection

    init(section: CardDetailModel.LegalitySection) {
        self.section = section
    }

    var body: some View {
        VStack(alignment: .leading, spacing: Spacing.md) {
            Text(CardDetailModel.legalityHeading)
                .font(.typeHeading)
                .foregroundStyle(Color.grimoire.textStrong)
                .accessibilityAddTraits(.isHeader)
            switch section {
            case .list(let rows, let asOf):
                VStack(alignment: .leading, spacing: Spacing.xs) {
                    ForEach(rows) { row in
                        LegalityRowView(row: row)
                        if row.id != rows.last?.id { Divider() }
                    }
                }
                .surfacePanel()
                if let asOf { note(asOf) }
            case .pending(let sentence):
                note(sentence)
            }
        }
    }

    private func note(_ text: String) -> some View {
        Text(text)
            .font(.typeSmall)
            .foregroundStyle(Color.grimoire.muted)
    }
}

/// A format and the card's status in it, at the two ends of a row, or stacked when they do not
/// fit. VoiceOver reads both as one element.
private struct LegalityRowView: View {
    let row: LegalityRow

    var body: some View {
        ViewThatFits(in: .horizontal) {
            HStack(spacing: 0) {
                format
                Spacer(minLength: Spacing.md)
                status
            }
            VStack(alignment: .leading, spacing: Spacing.hair) {
                format
                status
            }
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(CardDetailModel.legalityAccessibilityLabel(row))
        .accessibilityIdentifier("legality \(row.format.key)")
    }

    private var format: some View {
        Text(row.format.label)
            .font(.typeSmall.weight(.semibold))
            .foregroundStyle(Color.grimoire.text)
    }

    private var status: some View {
        Text(row.status.displayText)
            .font(.typeCaption.weight(.bold))
            .textCase(.uppercase)
            .foregroundStyle(statusColor)
    }

    private var statusColor: Color {
        switch row.status {
        case .legal: Color.grimoire.successText
        case .notLegal: Color.grimoire.muted
        case .restricted: Color.grimoire.warningText
        case .banned: Color.grimoire.dangerText
        }
    }
}
