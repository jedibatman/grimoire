// The enlarged card image (change add-ios-catalog-and-collection, Decision 6; redrawn by change
// improve-ios-image-viewer): the `large` image alone, aspect-fit and never cropped, centered
// over a shade through which the screen that opened it shows, with the same placeholder as
// everywhere else. A tap on the shade, the Close button, VoiceOver's escape gesture, or a
// keyboard's Escape closes it. Pinch, drag, and double tap zoom the image inside its own frame,
// so the shade around it stays in reach. The viewer fades in and out by itself: `imageViewer`
// presents its cover without the system's slide.
import SwiftUI

struct ImageViewer: View {
    static let closeLabel = "Close Enlarged Image"
    static let imageIdentifier = "enlarged image"

    private static let closeCircle: CGFloat = 32
    private static let closeGlyph: CGFloat = 15

    let viewed: ViewedImage
    let onClose: () -> Void

    @State private var shown = false
    @State private var closing = false
    @State private var zoom = ImageZoom()
    @State private var frameSize = CGSize.zero
    /// The zoom the current gesture started from; nil between gestures.
    @State private var gestureStart: ImageZoom?
    /// Whether the current gesture has become a pinch. From then on its drag is ignored, so
    /// the pinch's moving center does not also pan the image.
    @State private var pinched = false
    /// Whether fingers are on the image. It goes back to false when the system cancels the
    /// gesture too, which `onEnded` never hears about.
    @GestureState private var gesturing = false
    @AccessibilityFocusState private var imageFocused: Bool
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    /// `onClose` runs after the fade out; the presenter removes the cover without animation.
    init(viewed: ViewedImage, onClose: @escaping () -> Void) {
        self.viewed = viewed
        self.onClose = onClose
    }

    var body: some View {
        ZStack {
            // The gesture comes before `ignoresSafeArea`, so it reaches the screen's edges too.
            Color.grimoire.backdrop
                .contentShape(Rectangle())
                .onTapGesture { close() }
                .ignoresSafeArea()
                .accessibilityHidden(true)
            image
                .padding(.horizontal, Spacing.lg)
                .padding(.bottom, Spacing.lg)
                .padding(.top, Size.controlHeight + Spacing.sm)
            closeButton
                .padding([.top, .trailing], Spacing.sm)
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topTrailing)
        }
        .opacity(shown ? 1 : 0)
        .accessibilityElement(children: .contain)
        .accessibilityAddTraits(.isModal)
        .accessibilityAction(.escape) { close() }
        .onAppear {
            withAnimation(Motion.fast) { shown = true }
            imageFocused = true
        }
    }

    /// The image, zoomed inside a frame of its own size. The gestures and the frame's size come
    /// after the clip, so they see the frame as it is unzoomed.
    private var image: some View {
        CardImageView(url: viewed.url, placeholderName: viewed.title)
            .scaleEffect(zoom.scale)
            .offset(zoom.offset)
            .aspectRatio(CardImageView.aspectRatio, contentMode: .fit)
            .clipShape(RoundedRectangle(cornerRadius: Radius.card))
            .contentShape(Rectangle())
            .gesture(SpatialTapGesture(count: 2).onEnded { tap in
                rest(at: zoom.toggled(at: tap.location, in: frameSize))
            })
            .simultaneousGesture(pinchAndDrag)
            .onChange(of: gesturing) {
                guard !gesturing else { return }
                gestureStart = nil
                pinched = false
                rest(at: zoom.settled())
            }
            .onGeometryChange(for: CGSize.self) { $0.size } action: { size in
                frameSize = size
                // A smaller frame allows a smaller offset.
                zoom = .panned(zoom, by: .zero, in: size)
            }
            .accessibilityElement(children: .combine)
            .accessibilityAddTraits(.isImage)
            .accessibilityIdentifier(Self.imageIdentifier)
            .accessibilityValue(zoom.accessibilityValue ?? "")
            .accessibilityFocused($imageFocused)
            .accessibilitySortPriority(1)
    }

    private var pinchAndDrag: some Gesture {
        MagnifyGesture()
            .simultaneously(with: DragGesture())
            .updating($gesturing) { _, gesturing, _ in gesturing = true }
            .onChanged { gesture in
                if let pinch = gesture.first {
                    if !pinched {
                        // Zoom from where a drag has already moved the image.
                        gestureStart = zoom
                        pinched = true
                    }
                    zoom = .magnified(
                        gestureStart ?? zoom, by: pinch.magnification, around: pinch.startLocation, in: frameSize)
                } else if !pinched, let drag = gesture.second {
                    let start = gestureStart ?? zoom
                    gestureStart = start
                    zoom = .panned(start, by: drag.translation, in: frameSize)
                }
            }
    }

    private var closeButton: some View {
        Button { close() } label: {
            Image(systemName: "xmark")
                .font(.system(size: Self.closeGlyph, weight: .semibold))
                .foregroundStyle(Color.grimoire.textStrong)
                .frame(width: Self.closeCircle, height: Self.closeCircle)
                .background(Color.grimoire.surface, in: Circle())
                .frame(width: Size.controlHeight, height: Size.controlHeight)
                .contentShape(Rectangle())
        }
        .buttonStyle(.borderless)
        .keyboardShortcut(.cancelAction)
        .accessibilityLabel(Self.closeLabel)
        .accessibilityShowsLargeContentViewer {
            Label(Self.closeLabel, systemImage: "xmark")
        }
    }

    /// Moves to `zoom` once the fingers are off the image; at once under Reduce Motion.
    private func rest(at zoom: ImageZoom) {
        guard zoom != self.zoom else { return }
        withAnimation(reduceMotion ? nil : Motion.fast) { self.zoom = zoom }
    }

    /// Fades out, then has the presenter remove the viewer. Only the first call counts.
    private func close() {
        guard !closing else { return }
        closing = true
        withAnimation(Motion.fast) {
            shown = false
        } completion: {
            onClose()
        }
    }
}

/// Shows the viewer over the whole screen, a sheet included, for as long as `item` holds an
/// image. The cover is clear and appears and leaves without animation, so the viewer's own fade
/// is the only one, and the screen under it never goes away.
private struct ImageViewerPresenter: ViewModifier {
    @Binding var item: ViewedImage?
    /// What the cover shows: `item`, set in a transaction without animation.
    @State private var presented: ViewedImage?

    func body(content: Content) -> some View {
        content
            .fullScreenCover(item: cover) { viewed in
                ImageViewer(viewed: viewed) { item = nil }
                    .presentationBackground(.clear)
            }
            .onChange(of: item?.id) {
                var transaction = Transaction()
                transaction.disablesAnimations = true
                withTransaction(transaction) { presented = item }
            }
    }

    private var cover: Binding<ViewedImage?> {
        Binding {
            presented
        } set: { viewed in
            presented = viewed
            if viewed == nil { item = nil }
        }
    }
}

extension View {
    /// Presents the enlarged image viewer for `item` over a shaded backdrop, without the
    /// system's slide, and sets `item` to nil when it closes.
    func imageViewer(item: Binding<ViewedImage?>) -> some View {
        modifier(ImageViewerPresenter(item: item))
    }
}
