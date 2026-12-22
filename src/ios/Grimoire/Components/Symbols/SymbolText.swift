// Text with card symbols inline (change add-ios-symbol-and-print-images, Decisions 3 and 4),
// replacing change add-ios-catalog-and-collection's mana symbol view: the table splits the text
// into words and symbols, each symbol draws as `SymbolImage` at the text style's height, the
// words and symbols of a line wrap between words, and line breaks are kept. VoiceOver reads the
// whole text as one element, each symbol as its English text and adjacent symbols apart by commas.
import GrimoireData
import SwiftUI
import UIKit

struct SymbolText: View {
    let text: String
    let table: CatalogSymbolTable
    /// The style the caller sets the text in: `.body` for `.typeBody`, `.subheadline` for `.typeSmall`.
    let textStyle: UIFont.TextStyle

    init(_ text: String, table: CatalogSymbolTable, textStyle: UIFont.TextStyle = .body) {
        self.text = text
        self.table = table
        self.textStyle = textStyle
    }

    /// How each symbol of `text` is drawn, in order: what each `SymbolImage` in the text shows.
    static func renderings(_ text: String, table: CatalogSymbolTable, bundle: Bundle = .main) -> [SymbolRendering] {
        table.segments(text).compactMap { segment in
            guard case .symbol(let symbol) = segment else { return nil }
            return SymbolImage.rendering(symbol, bundle: bundle)
        }
    }

    var body: some View {
        let lines = text.split(separator: "\n", omittingEmptySubsequences: false).map(String.init)
        VStack(alignment: .leading, spacing: Spacing.xxs) {
            ForEach(lines.indices, id: \.self) { index in
                line(table.segments(lines[index]))
            }
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(CatalogSymbolTable.spokenText(table.segments(text)))
    }

    /// One line: its words and symbols wrap as one flow; an empty line keeps its height.
    @ViewBuilder
    private func line(_ segments: [SymbolSegment]) -> some View {
        if segments.isEmpty {
            Text(" ")
        } else {
            let pieces = Self.pieces(segments)
            // The gaps are indexed by subview, so each piece must make exactly one.
            FlowLayout(gaps: Self.gaps(pieces), lineSpacing: Spacing.hair) {
                ForEach(Array(pieces.enumerated()), id: \.offset) { _, piece in
                    switch piece {
                    case .text(let word):
                        Text(word)
                    case .symbol(let symbol):
                        SymbolImage(symbol.symbol, table: table, textStyle: textStyle)
                    }
                }
            }
        }
    }

    /// The segments with text split after each space, so a line wraps between words.
    private static func pieces(_ segments: [SymbolSegment]) -> [SymbolSegment] {
        segments.flatMap { segment -> [SymbolSegment] in
            guard case .text(let text) = segment else { return [segment] }
            var words: [SymbolSegment] = []
            var word = ""
            for character in text {
                word.append(character)
                if character == " " {
                    words.append(.text(word))
                    word = ""
                }
            }
            if !word.isEmpty { words.append(.text(word)) }
            return words
        }
    }

    /// The space between each piece and the next: a hair where either is a symbol, and none
    /// between two words, which keep their own spaces.
    static func gaps(_ pieces: [SymbolSegment]) -> [CGFloat] {
        zip(pieces, pieces.dropFirst()).map { piece, next in
            if case .text = piece, case .text = next { return 0 }
            return Spacing.hair
        }
    }
}
