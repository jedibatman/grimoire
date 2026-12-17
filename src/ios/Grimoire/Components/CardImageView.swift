// A card image (change add-ios-catalog-and-collection, Decision 6): loaded from the image cache
// only when shown, aspect-fit at the card's 488:680 ratio and never cropped, so the artist and
// copyright line always show. A missing image is a normal state, never an error: a placeholder
// with the card's name, which adds "Image not downloaded." when the phone is offline. Decoded
// images stay in memory, up to 50 MB, so a list or a return to a card does not decode again.
// A print thumbnail uses the `.compact` style (change add-ios-symbol-and-print-images,
// Decision 5): the same card-shaped placeholder with no text, hidden from VoiceOver.
import GrimoireData
import SwiftUI
import UIKit

struct CardImageView: View {
    enum Style { case full, compact }

    let url: URL?
    let placeholderName: String
    let style: Style

    @Environment(AppModel.self) private var appModel
    @State private var image: UIImage?
    @State private var offline = false

    static let aspectRatio: CGFloat = 488.0 / 680.0
    static let notDownloaded = "Image not downloaded."

    init(url: URL?, placeholderName: String, style: Style = .full) {
        self.url = url
        self.placeholderName = placeholderName
        self.style = style
    }

    /// The placeholder's text lines: `.full` the name, plus "Image not downloaded." when offline; `.compact` none.
    static func placeholderLines(style: Style, offline: Bool, name: String) -> [String] {
        switch style {
        case .compact: []
        case .full: offline ? [name, notDownloaded] : [name]
        }
    }

    var body: some View {
        ZStack {
            if let image {
                Image(uiImage: image)
                    .resizable()
                    .aspectRatio(contentMode: .fit)
                    .accessibilityLabel(placeholderName)
            } else {
                placeholder
            }
        }
        .aspectRatio(Self.aspectRatio, contentMode: .fit)
        .task(id: url) { await load() }
    }

    private var placeholder: some View {
        RoundedRectangle(cornerRadius: Radius.card)
            .fill(Color.grimoire.surfaceSunken)
            .overlay(RoundedRectangle(cornerRadius: Radius.card).strokeBorder(Color.grimoire.border))
            .overlay {
                let lines = Self.placeholderLines(style: style, offline: offline, name: placeholderName)
                if !lines.isEmpty {
                    VStack(spacing: Spacing.sm) {
                        ForEach(lines.indices, id: \.self) { index in
                            Text(lines[index])
                                .font(index == 0 ? .typeHeadline : .typeSmall)
                                .foregroundStyle(index == 0 ? Color.grimoire.textStrong : Color.grimoire.muted)
                        }
                    }
                    .multilineTextAlignment(.center)
                    .padding(Padding.panel)
                }
            }
            .accessibilityElement(children: .combine)
            .accessibilityHidden(style == .compact)
    }

    /// The image from memory, else the disk cache, else a download when online.
    private func load() async {
        offline = false
        guard let url else {
            image = nil
            return
        }
        if let remembered = DecodedImageMemory.shared.image(for: url) {
            image = remembered
            return
        }
        image = nil
        guard let images = appModel.images else { return }
        let data: Data
        switch await Self.fetch(url, images: images, network: appModel.networkStatus) {
        case .data(let fetched): data = fetched
        case .notDownloaded:
            offline = true
            return
        case .unavailable: return
        }
        guard let decoded = await UIImage(data: data)?.byPreparingForDisplay(), !Task.isCancelled else { return }
        DecodedImageMemory.shared.insert(decoded, for: url)
        image = decoded
    }

    enum Fetched: Equatable {
        case data(Data)
        /// Offline with nothing cached: the placeholder says "Image not downloaded.".
        case notDownloaded
        /// No image to be had now (a 404, a body that is not an image, or a failed download).
        case unavailable
    }

    /// The bytes for `url`: the disk cache's, else a download when the network is available.
    /// Offline with nothing cached, it sends no request.
    static func fetch(_ url: URL, images: CardImageCache, network: any NetworkStatus) async -> Fetched {
        if let cached = await images.cachedData(for: url) { return .data(cached) }
        guard await network.isAvailable else { return .notDownloaded }
        return await images.data(for: url).map(Fetched.data) ?? .unavailable
    }
}

/// Decoded card images in memory, at most 50 MB by their pixel bytes, evicted by the system's
/// cache when over. NSCache is safe to use from any thread, which makes `@unchecked Sendable` sound.
final class DecodedImageMemory: @unchecked Sendable {
    static let limitBytes = 52_428_800
    static let shared = DecodedImageMemory()

    private let cache = NSCache<NSURL, UIImage>()

    init(limitBytes: Int = DecodedImageMemory.limitBytes) {
        cache.totalCostLimit = limitBytes
    }

    func image(for url: URL) -> UIImage? {
        cache.object(forKey: url as NSURL)
    }

    func insert(_ image: UIImage, for url: URL) {
        cache.setObject(image, forKey: url as NSURL, cost: Self.cost(of: image))
    }

    /// Forgets every image. For tests that count image requests.
    func removeAll() {
        cache.removeAllObjects()
    }

    /// The decoded pixels' bytes.
    static func cost(of image: UIImage) -> Int {
        if let cgImage = image.cgImage { return cgImage.bytesPerRow * cgImage.height }
        return Int(image.size.width * image.scale * image.size.height * image.scale * 4)
    }
}
