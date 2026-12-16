// The enlarged card image (change add-ios-catalog-and-collection, Decision 6): the `large`
// image, aspect-fit and never cropped, with the same placeholder as everywhere else.
import SwiftUI

struct ImageViewer: View {
    let url: URL?
    let name: String

    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            CardImageView(url: url, placeholderName: name)
                .padding(Padding.panel)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(Color.grimoire.bg)
                .navigationTitle(name)
                .navigationBarTitleDisplayMode(.inline)
                .toolbar {
                    ToolbarItem(placement: .confirmationAction) {
                        Button("Done") { dismiss() }
                    }
                }
        }
    }
}
