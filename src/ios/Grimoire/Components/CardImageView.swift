// A card image (change add-ios-catalog-and-collection, Decision 6): loaded from the image cache
// only when shown, aspect-fit at the card's 488:680 ratio and never cropped, so the artist and
// copyright line always show. A missing image is a normal state, never an error: a placeholder
// with the card's name, which adds "Image not downloaded." when the phone is offline. Decoded
// images stay in memory, up to 50 MB, so a list or a return to a card does not decode again.
import GrimoireData
import SwiftUI
import UIKit

struct CardImageView: View {
    let url: URL?
    let placeholderName: String

    @Environment(AppModel.self) private var appModel
    @State private var image: UIImage?
    @State private var offline = false

    static let aspectRatio: CGFloat = 488.0 / 680.0
    static let notDownloaded = "Image not downloaded."

    init(url: URL?, placeholderName: String) {
        self.url = url
        self.placeholderName = placeholderName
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
                VStack(spacing: Spacing.sm) {
                    Text(placeholderName)
                        .font(.typeHeadline)
                        .foregroundStyle(Color.grimoire.textStrong)
                    if offline {
                        Text(Self.notDownloaded)
                            .font(.typeSmall)
                            .foregroundStyle(Color.grimoire.muted)
                    }
                }
                .multilineTextAlignment(.center)
                .padding(Padding.panel)
            }
            .accessibilityElement(children: .combine)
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
        var data = await images.cachedData(for: url)
        if data == nil {
            guard await appModel.networkStatus.isAvailable else {
                offline = true
                return
            }
            data = await images.data(for: url)
        }
        guard let data, let decoded = await UIImage(data: data)?.byPreparingForDisplay(), !Task.isCancelled else { return }
        DecodedImageMemory.shared.insert(decoded, for: url)
        image = decoded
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

    /// The decoded pixels' bytes.
    static func cost(of image: UIImage) -> Int {
        if let cgImage = image.cgImage { return cgImage.bytesPerRow * cgImage.height }
        return Int(image.size.width * image.scale * image.size.height * image.scale * 4)
    }
}
