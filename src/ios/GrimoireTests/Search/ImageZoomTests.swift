// The enlarged image's zoom (change improve-ios-image-viewer, Decision 3 and Zoom Values, and
// the spec's "Enlarged Image Viewer On The Phone"), for a 300 by 420 point frame: the scale
// stays between 1 and 4, the point under the fingers stays still, and the image's edges never
// come inside the frame.
import CoreGraphics
import Testing

@testable import Grimoire

struct ImageZoomTests {
    static let size = CGSize(width: 300, height: 420)
    static let center = CGPoint(x: 150, y: 210)

    @Test func startsUnzoomedWithNoAccessibilityValue() {
        let zoom = ImageZoom()
        #expect(zoom.scale == 1)
        #expect(zoom.offset == .zero)
        #expect(!zoom.isZoomed)
        #expect(zoom.accessibilityValue == nil)
    }

    @Test func magnifyingClampsBetweenOneAndFour() {
        #expect(ImageZoom.magnified(ImageZoom(), by: 0.5, around: Self.center, in: Self.size).scale == 1)
        #expect(ImageZoom.magnified(ImageZoom(), by: 10, around: Self.center, in: Self.size).scale == 4)
    }

    @Test func magnifyingAroundTheCenterKeepsNoOffset() {
        let zoom = ImageZoom.magnified(ImageZoom(), by: 2, around: Self.center, in: Self.size)
        #expect(zoom == ImageZoom(scale: 2))
    }

    @Test func magnifyingAroundAPointKeepsThatPointStill() {
        let zoom = ImageZoom.magnified(ImageZoom(), by: 2, around: CGPoint(x: 75, y: 105), in: Self.size)
        #expect(zoom == ImageZoom(scale: 2, offset: CGSize(width: 75, height: 105)))
        // A second pinch starts from a zoomed, moved image, and stops at 4.
        #expect(ImageZoom.magnified(zoom, by: 10, around: CGPoint(x: 75, y: 105), in: Self.size)
            == ImageZoom(scale: 4, offset: CGSize(width: 225, height: 315)))
    }

    @Test func panningStartsFromWhereTheImageIs() {
        let start = ImageZoom(scale: 2, offset: CGSize(width: 50, height: 20))
        #expect(ImageZoom.panned(start, by: CGSize(width: 30, height: -40), in: Self.size)
            == ImageZoom(scale: 2, offset: CGSize(width: 80, height: -20)))
    }

    @Test func zoomingOutPullsTheOffsetBackInside() {
        let start = ImageZoom(scale: 4, offset: CGSize(width: 450, height: 630))
        let zoom = ImageZoom.magnified(start, by: 0.5, around: Self.center, in: Self.size)
        #expect(zoom == ImageZoom(scale: 2, offset: CGSize(width: 150, height: 210)))
    }

    @Test func panningIsClampedToTheZoomedImagesEdges() {
        let zoom = ImageZoom.panned(ImageZoom(scale: 2), by: CGSize(width: 500, height: -500), in: Self.size)
        #expect(zoom == ImageZoom(scale: 2, offset: CGSize(width: 150, height: -210)))
    }

    @Test func panningUnzoomedDoesNothing() {
        #expect(ImageZoom.panned(ImageZoom(), by: CGSize(width: 40, height: 40), in: Self.size) == ImageZoom())
    }

    @Test func doubleTapZoomsTo250PercentAroundTheTapAndBack() {
        let point = CGPoint(x: 75, y: 105)
        let zoomed = ImageZoom().toggled(at: point, in: Self.size)
        #expect(zoomed == ImageZoom(scale: 2.5, offset: CGSize(width: 112.5, height: 157.5)))
        #expect(zoomed.toggled(at: point, in: Self.size) == ImageZoom())
    }

    @Test func aNearlyUnzoomedPinchSettlesToNone() {
        #expect(ImageZoom(scale: 1.005).settled() == ImageZoom())
        #expect(ImageZoom(scale: 1.5).settled() == ImageZoom(scale: 1.5))
    }

    @Test func theAccessibilityValueNamesTheZoom() {
        #expect(ImageZoom(scale: 2.5).accessibilityValue == "Zoomed to 250%")
        #expect(ImageZoom(scale: 1.333).accessibilityValue == "Zoomed to 133%")
    }
}
