// A print's thumbnail in a print list (change add-ios-symbol-and-print-images, Decision 5): the
// print's front face at Scryfall's `small` size, 56 points wide at the card's ratio, through the
// image cache like any card image, with the blank `.compact` placeholder. Given `onTap`, it is a
// borderless button read as "Image of {SET} #{number}" that opens the enlarged viewer.
import GrimoireData
import SwiftUI

/// What the enlarged viewer shows: an image and its title.
struct ViewedImage: Identifiable {
    let url: URL?
    let title: String
    var id: String { "\(url?.absoluteString ?? "")\n\(title)" }

    /// A print's `large` image, titled `{card name}, {SET} #{number}`: what a print row's
    /// thumbnail opens on card detail and in Choose Printing.
    @MainActor static func print(_ print: EffectivePrint, cardName: String) -> ViewedImage {
        ViewedImage(url: print.imageURL(.large), title: "\(cardName), \(CardDetailModel.printTitle(print.base))")
    }
}

struct PrintThumbnail: View {
    static let width: CGFloat = 56

    let print: EffectivePrint
    /// The row's title, `{SET} #{number}`.
    let title: String
    let onTap: (() -> Void)?

    init(print: EffectivePrint, title: String, onTap: (() -> Void)?) {
        self.print = print
        self.title = title
        self.onTap = onTap
    }

    var body: some View {
        if let onTap {
            Button(action: onTap) { image }
                .buttonStyle(.borderless)
                .accessibilityLabel("Image of \(title)")
        } else {
            image
                .accessibilityHidden(true)
        }
    }

    private var image: some View {
        CardImageView(url: print.imageURL(.small), placeholderName: title, style: .compact)
            .frame(width: Self.width, height: Self.width / CardImageView.aspectRatio)
    }
}
