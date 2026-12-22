// The arithmetic of the wrapping row layout (change improve-ios-card-detail, Decision 3): each
// pair's own gap inside a row, none at a row's ends, and rows a line spacing apart.
import CoreGraphics
import SwiftUI
import Testing

@testable import Grimoire

@MainActor
struct FlowLayoutTests {
    private func size(_ sizes: [CGSize], gaps: [CGFloat], width: CGFloat?) -> CGSize {
        FlowLayout.size(of: sizes, gaps: gaps, proposal: ProposedViewSize(width: width, height: nil), lineSpacing: 3)
    }

    private func frames(_ sizes: [CGSize], gaps: [CGFloat], width: CGFloat) -> [CGRect] {
        FlowLayout.frames(
            of: sizes, gaps: gaps, proposal: ProposedViewSize(width: width, height: nil),
            bounds: CGRect(x: 16, y: 100, width: width, height: 1000), lineSpacing: 3)
    }

    @Test func piecesInARowAreTheirGapApartAndAMissingGapIsZero() {
        let sizes = Array(repeating: CGSize(width: 10, height: 20), count: 4)
        #expect(frames(sizes, gaps: [2, 5], width: 200).map(\.minX) == [16, 28, 43, 53])
        #expect(size(sizes, gaps: [2, 5], width: 200) == CGSize(width: 47, height: 20))
    }

    @Test func theGapAtAWrapIsDroppedAndRowsAreALineSpacingApart() {
        let sizes = Array(repeating: CGSize(width: 40, height: 20), count: 4)
        // Two pieces and their gap fill the row to the point; the third starts at the margin.
        #expect(frames(sizes, gaps: [6, 6, 6], width: 86) == [
            CGRect(x: 16, y: 100, width: 40, height: 20), CGRect(x: 62, y: 100, width: 40, height: 20),
            CGRect(x: 16, y: 123, width: 40, height: 20), CGRect(x: 62, y: 123, width: 40, height: 20),
        ])
        #expect(size(sizes, gaps: [6, 6, 6], width: 86) == CGSize(width: 86, height: 43))
        // A hair less, and each piece has its own row, with no gap counted.
        #expect(size(sizes, gaps: [6, 6, 6], width: 85) == CGSize(width: 40, height: 89))
    }

    @Test func eachPieceIsCenteredOnItsRow() {
        let sizes = [CGSize(width: 10, height: 10), CGSize(width: 10, height: 30), CGSize(width: 10, height: 20)]
        #expect(frames(sizes, gaps: [0, 0], width: 200).map(\.minY) == [110, 100, 105])
    }

    @Test func aPieceWiderThanTheProposalGetsItsOwnRow() {
        let sizes = [CGSize(width: 10, height: 20), CGSize(width: 90, height: 20), CGSize(width: 10, height: 20)]
        #expect(frames(sizes, gaps: [2, 2], width: 50).map(\.origin) == [
            CGPoint(x: 16, y: 100), CGPoint(x: 16, y: 123), CGPoint(x: 16, y: 146),
        ])
    }

    /// Widths in thirds of a point, whose sum depends in its last bit on the order of adding: a row
    /// placed in exactly the width it reported, or a pixel less, keeps the rows it reported.
    @Test(arguments: [0, 1.0 / 3])
    func placingKeepsTheRowsTheSizeCounted(narrower: CGFloat) {
        let widths: [CGFloat] = [212.0 / 3, 32, 218.0 / 3, 35, 17, 17, 14.0 / 3]
        let sizes = widths.map { CGSize(width: $0, height: 20) }
        let gaps = [CGFloat](repeating: 2, count: 6)
        let proposal = ProposedViewSize(width: 361, height: nil)
        let reported = FlowLayout.size(of: sizes, gaps: gaps, proposal: proposal, lineSpacing: 3)
        #expect(reported.height == 20)
        let bounds = CGRect(x: 16, y: 100, width: reported.width - narrower, height: reported.height)
        let frames = FlowLayout.frames(of: sizes, gaps: gaps, proposal: proposal, bounds: bounds, lineSpacing: 3)
        #expect(frames.allSatisfy { $0.maxY <= bounds.maxY }, "\(frames)")
    }

    /// A parent that gives much less than it offered gets rows that fit what it gave.
    @Test func rowsFitBoundsMuchNarrowerThanTheProposal() {
        let sizes = Array(repeating: CGSize(width: 40, height: 20), count: 2)
        let frames = FlowLayout.frames(
            of: sizes, gaps: [0], proposal: ProposedViewSize(width: 200, height: nil),
            bounds: CGRect(x: 0, y: 0, width: 50, height: 43), lineSpacing: 3)
        #expect(frames.map(\.origin) == [.zero, CGPoint(x: 0, y: 23)])
    }

    @Test func noProposedWidthGivesOneRow() {
        let sizes = Array(repeating: CGSize(width: 400, height: 20), count: 5)
        #expect(size(sizes, gaps: [1, 1, 1, 1], width: nil) == CGSize(width: 2004, height: 20))
    }

    @Test func nothingHasNoSize() {
        #expect(size([], gaps: [], width: 100) == .zero)
        #expect(frames([], gaps: [], width: 100).isEmpty)
    }
}
