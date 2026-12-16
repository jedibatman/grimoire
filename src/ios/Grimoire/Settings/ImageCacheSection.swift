// The image cache in Settings (change add-ios-catalog-and-collection, Decision 6 and Global
// Constraints, "App Strings"): its size and Clear Image Cache, which asks first. A confirmed
// clear deletes every cached image and records image_cache_cleared with the mebibytes removed;
// the collection is untouched.
import GrimoireData
import GrimoireEvents
import Observation
import SwiftUI

@MainActor @Observable
final class ImageCacheSectionModel {
    /// The cache's bytes; nil until loaded.
    private(set) var size: Int64?
    var confirmingClear = false

    @ObservationIgnored private let appModel: AppModel

    init(appModel: AppModel) {
        self.appModel = appModel
    }

    var sizeText: String { size.map { $0.formatted(.byteCount(style: .memory)) } ?? "" }

    func load() async {
        size = await appModel.images?.totalBytes()
    }

    func requestClear() {
        confirmingClear = true
    }

    func cancelClear() {
        confirmingClear = false
    }

    /// Clears the cache, records the clear, and reloads the size.
    func confirmClear() async {
        confirmingClear = false
        guard let images = appModel.images else { return }
        let removed = await images.clear()
        appModel.record(ImageCacheCleared(removedMb: Self.removedMegabytes(removed)))
        size = await images.totalBytes()
    }

    /// `bytes` in mebibytes (the unit of the cache's 300 MB cap), to the nearest whole one.
    static func removedMegabytes(_ bytes: Int64) -> Int {
        Int((Double(bytes) / 1_048_576).rounded())
    }
}

struct ImageCacheSection: View {
    @State private var model: ImageCacheSectionModel

    init(appModel: AppModel) {
        _model = State(initialValue: ImageCacheSectionModel(appModel: appModel))
    }

    var body: some View {
        @Bindable var model = model
        Section {
            LabeledContent("Image Cache", value: model.sizeText)
            Button("Clear Image Cache", role: .destructive) { model.requestClear() }
                .disabled(model.size == nil)
                .alert("Clear Image Cache?", isPresented: $model.confirmingClear) {
                    Button("Clear", role: .destructive) { Task { await model.confirmClear() } }
                    Button("Cancel", role: .cancel) { model.cancelClear() }
                } message: {
                    Text("Card images will download again when you view them.")
                }
        }
        .task { await model.load() }
    }
}
