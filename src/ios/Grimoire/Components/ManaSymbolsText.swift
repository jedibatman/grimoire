// Mana symbols (change add-ios-catalog-and-collection, Decision 5): each brace symbol the
// catalog's symbol list holds shows offline as a small capsule with the symbol's text (`{2}{R}`
// shows "2" and "R"), read by VoiceOver as the list's English label. No image is fetched. Any
// other text, an unknown symbol included, stays as written; line breaks are kept.
import SwiftUI

struct ManaSymbolsText: View {
    enum Segment: Equatable {
        case text(String)
        case symbol(String, label: String)
    }

    let text: String
    /// The catalog's symbol list: `{R}` to its English text (`CatalogSearch.symbols()`).
    let symbols: [String: String]

    init(_ text: String, symbols: [String: String]) {
        self.text = text
        self.symbols = symbols
    }

    /// `text` split into runs of text and the symbols `symbols` holds.
    static func segments(_ text: String, symbols: [String: String]) -> [Segment] {
        var segments: [Segment] = []
        var pending = ""
        var rest = Substring(text)
        while let open = rest.firstIndex(of: "{") {
            guard let close = rest[open...].firstIndex(of: "}") else { break }
            let symbol = String(rest[open...close])
            pending += rest[..<open]
            if let label = symbols[symbol] {
                if !pending.isEmpty { segments.append(.text(pending)) }
                pending = ""
                segments.append(.symbol(String(symbol.dropFirst().dropLast()), label: label))
            } else {
                pending += symbol
            }
            rest = rest[rest.index(after: close)...]
        }
        pending += rest
        if !pending.isEmpty { segments.append(.text(pending)) }
        return segments
    }

    /// What VoiceOver reads: the text with each symbol's label, adjacent symbols apart by commas.
    static func spokenText(_ segments: [Segment]) -> String {
        var spoken = ""
        var previousWasSymbol = false
        for segment in segments {
            switch segment {
            case .text(let text):
                spoken += text
                previousWasSymbol = false
            case .symbol(_, let label):
                if previousWasSymbol { spoken += ", " }
                spoken += label
                previousWasSymbol = true
            }
        }
        return spoken
    }

    var body: some View {
        let lines = text.split(separator: "\n", omittingEmptySubsequences: false).map(String.init)
        VStack(alignment: .leading, spacing: Spacing.xxs) {
            ForEach(lines.indices, id: \.self) { index in
                line(Self.segments(lines[index], symbols: symbols))
            }
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Self.spokenText(Self.segments(text, symbols: symbols)))
    }

    /// One line: its words and symbols wrap as one flow; an empty line keeps its height.
    @ViewBuilder
    private func line(_ segments: [Segment]) -> some View {
        if segments.isEmpty {
            Text(" ")
        } else {
            FlowLayout(spacing: Spacing.hair) {
                ForEach(Array(Self.pieces(segments).enumerated()), id: \.offset) { _, piece in
                    switch piece {
                    case .text(let word):
                        Text(word)
                    case .symbol(let symbol, _):
                        Text(symbol)
                            .font(.typeCaption.weight(.semibold))
                            .foregroundStyle(Color.grimoire.textStrong)
                            .padding(.horizontal, Spacing.xxs)
                            .background(Capsule().fill(Color.grimoire.surfaceSunken))
                            .overlay(Capsule().strokeBorder(Color.grimoire.border))
                    }
                }
            }
        }
    }

    /// The segments with text split after each space, so a line wraps between words.
    private static func pieces(_ segments: [Segment]) -> [Segment] {
        segments.flatMap { segment -> [Segment] in
            guard case .text(let text) = segment else { return [segment] }
            var words: [Segment] = []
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
}

/// Places its subviews left to right, `spacing` apart, wrapping to a new row (also `spacing`
/// apart) when the width runs out.
struct FlowLayout: Layout {
    var spacing: CGFloat

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let rows = arrange(subviews, width: proposal.width ?? .infinity)
        let width = rows.map(\.width).max() ?? 0
        let height = rows.map(\.height).reduce(0, +) + spacing * CGFloat(max(0, rows.count - 1))
        return CGSize(width: width, height: height)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        var y = bounds.minY
        for row in arrange(subviews, width: bounds.width) {
            var x = bounds.minX
            for index in row.indices {
                let size = measure(subviews[index], width: bounds.width)
                subviews[index].place(
                    at: CGPoint(x: x, y: y + (row.height - size.height) / 2), proposal: ProposedViewSize(size))
                x += size.width + spacing
            }
            y += row.height + spacing
        }
    }

    /// A subview's size, never wider than `width`: a word longer than a row wraps inside it.
    private func measure(_ subview: LayoutSubview, width: CGFloat) -> CGSize {
        subview.sizeThatFits(ProposedViewSize(width: width.isFinite ? width : nil, height: nil))
    }

    private struct Row {
        var indices: [Int] = []
        var width: CGFloat = 0
        var height: CGFloat = 0
    }

    private func arrange(_ subviews: Subviews, width: CGFloat) -> [Row] {
        var rows: [Row] = []
        var row = Row()
        for index in subviews.indices {
            let size = measure(subviews[index], width: width)
            let gap = row.indices.isEmpty ? 0 : spacing
            if !row.indices.isEmpty, row.width + gap + size.width > width {
                rows.append(row)
                row = Row()
            }
            row.width += (row.indices.isEmpty ? 0 : spacing) + size.width
            row.indices.append(index)
            row.height = max(row.height, size.height)
        }
        if !row.indices.isEmpty { rows.append(row) }
        return rows
    }
}
