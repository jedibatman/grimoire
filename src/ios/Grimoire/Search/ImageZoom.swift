// The enlarged image viewer's zoom (change improve-ios-image-viewer, Decision 3 and Zoom
// Values): how far the image is scaled about its frame's center, then moved. It is a value, so
// its geometry is tested without a gesture. The frame clips the image, and the offset is
// clamped so the image's edges never come inside the frame.
import CoreGraphics

/// The enlarged image's zoom: a scale about the frame's center, then an offset.
struct ImageZoom: Equatable, Sendable {
    static let maxScale: CGFloat = 4
    static let doubleTapScale: CGFloat = 2.5
    /// A pinch that ends below this scale returns to exactly 1.
    static let settleThreshold: CGFloat = 1.01

    let scale: CGFloat
    let offset: CGSize

    init(scale: CGFloat = 1, offset: CGSize = .zero) {
        self.scale = scale
        self.offset = offset
    }

    var isZoomed: Bool { scale > 1 }

    /// "Zoomed to {n}%" when zoomed; nil at 100%.
    var accessibilityValue: String? {
        isZoomed ? "Zoomed to \(Int((scale * 100).rounded()))%" : nil
    }

    /// `start` scaled by `magnification`, keeping the image point under `anchor` where it is.
    /// `anchor` is in the frame's coordinates, from its top left corner.
    static func magnified(
        _ start: ImageZoom, by magnification: CGFloat, around anchor: CGPoint, in size: CGSize
    ) -> ImageZoom {
        let scale = min(max(start.scale * magnification, 1), maxScale)
        let ratio = scale / start.scale
        // The anchor from the frame's center.
        let x = anchor.x - size.width / 2
        let y = anchor.y - size.height / 2
        let offset = CGSize(
            width: x - ratio * (x - start.offset.width),
            height: y - ratio * (y - start.offset.height))
        return ImageZoom(scale: scale, offset: clamped(offset, scale: scale, in: size))
    }

    /// `start` moved by `translation`, as far as the image's edges allow.
    static func panned(_ start: ImageZoom, by translation: CGSize, in size: CGSize) -> ImageZoom {
        let offset = CGSize(
            width: start.offset.width + translation.width,
            height: start.offset.height + translation.height)
        return ImageZoom(scale: start.scale, offset: clamped(offset, scale: start.scale, in: size))
    }

    /// A double tap at `point`: back to 100% when zoomed, else to 250% around the point.
    func toggled(at point: CGPoint, in size: CGSize) -> ImageZoom {
        isZoomed ? ImageZoom() : .magnified(self, by: Self.doubleTapScale, around: point, in: size)
    }

    /// The zoom to rest at once the fingers lift.
    func settled() -> ImageZoom {
        scale < Self.settleThreshold ? ImageZoom() : self
    }

    private static func clamped(_ offset: CGSize, scale: CGFloat, in size: CGSize) -> CGSize {
        let x = (scale - 1) * size.width / 2
        let y = (scale - 1) * size.height / 2
        return CGSize(width: min(max(offset.width, -x), x), height: min(max(offset.height, -y), y))
    }
}
