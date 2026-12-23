// Places its subviews in rows that wrap (change add-ios-catalog-and-collection, Decision 5;
// moved from the mana symbol view by change add-ios-symbol-and-print-images): the symbol views'
// words and symbols flow as one line of text. The space between two pieces is given per pair
// (change improve-ios-card-detail, Decision 3), so words keep only their own spaces.
import SwiftUI

/// Places its subviews left to right, wrapping to a new row when the width runs out, each
/// centered vertically on its row.
struct FlowLayout: Layout {
    /// `gaps[i]` is the space between subview `i` and `i + 1` when they share a row; none is
    /// added at a row's start or end. A missing entry is 0.
    var gaps: [CGFloat]
    /// The space between rows.
    var lineSpacing: CGFloat

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let sizes = measure(subviews, width: proposal.width ?? .infinity)
        return Self.size(of: sizes, gaps: gaps, proposal: proposal, lineSpacing: lineSpacing)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        let sizes = measure(subviews, width: Self.placementWidth(proposal: proposal, bounds: bounds))
        let frames = Self.frames(of: sizes, gaps: gaps, proposal: proposal, bounds: bounds, lineSpacing: lineSpacing)
        for (subview, frame) in zip(subviews, frames) {
            subview.place(at: frame.origin, proposal: ProposedViewSize(frame.size))
        }
    }

    /// Each subview's size, never wider than `width`: a word longer than a row wraps inside it.
    private func measure(_ subviews: Subviews, width: CGFloat) -> [CGSize] {
        let proposal = ProposedViewSize(width: width.isFinite ? width : nil, height: nil)
        return subviews.map { $0.sizeThatFits(proposal) }
    }

    /// The size reported for subviews measured at `sizes` under `proposal`.
    static func size(
        of sizes: [CGSize], gaps: [CGFloat], proposal: ProposedViewSize, lineSpacing: CGFloat
    ) -> CGSize {
        let rows = rows(of: sizes, gaps: gaps, width: proposal.width ?? .infinity)
        let height = rows.map(\.height).reduce(0, +) + lineSpacing * CGFloat(max(0, rows.count - 1))
        return CGSize(width: rows.map(\.width).max() ?? 0, height: height)
    }

    /// The width rows break at when placed: the width proposed, as when the size was reported, so
    /// the rows are the ones it counted, but never more than a point past the bounds. The reported
    /// width alone is not enough: a rounding difference would drop a row's last word onto a row
    /// that was not counted.
    private static func placementWidth(proposal: ProposedViewSize, bounds: CGRect) -> CGFloat {
        min(proposal.width ?? .infinity, bounds.width + 1)
    }

    /// Each subview's frame when the parent proposed `proposal` and placed the layout in `bounds`.
    static func frames(
        of sizes: [CGSize], gaps: [CGFloat], proposal: ProposedViewSize, bounds: CGRect, lineSpacing: CGFloat
    ) -> [CGRect] {
        var frames: [CGRect] = []
        var y = bounds.minY
        for row in rows(of: sizes, gaps: gaps, width: placementWidth(proposal: proposal, bounds: bounds)) {
            for (index, x) in zip(row.indices, row.offsets) {
                let size = sizes[index]
                frames.append(CGRect(
                    origin: CGPoint(x: bounds.minX + x, y: y + (row.height - size.height) / 2), size: size))
            }
            y += row.height + lineSpacing
        }
        return frames
    }

    private struct Row {
        var indices: [Int] = []
        /// Where each subview starts, from the row's start.
        var offsets: [CGFloat] = []
        var width: CGFloat = 0
        var height: CGFloat = 0
    }

    private static func rows(of sizes: [CGSize], gaps: [CGFloat], width: CGFloat) -> [Row] {
        var rows: [Row] = []
        var row = Row()
        for (index, size) in sizes.enumerated() {
            var offset: CGFloat = 0
            if !row.indices.isEmpty {
                let gap = gaps.indices.contains(index - 1) ? gaps[index - 1] : 0
                offset = row.width + gap
                if offset + size.width > width {
                    rows.append(row)
                    row = Row()
                    offset = 0
                }
            }
            row.indices.append(index)
            row.offsets.append(offset)
            row.width = offset + size.width
            row.height = max(row.height, size.height)
        }
        if !row.indices.isEmpty { rows.append(row) }
        return rows
    }
}
