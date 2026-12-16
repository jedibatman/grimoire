// Clear Image Cache in Settings (change add-ios-catalog-and-collection, Decision 6 and Event
// Table): a confirmed clear deletes the cached images and records one image_cache_cleared with
// the megabytes removed; a cancelled one deletes and records nothing.
import Foundation
import GrimoireData
import GrimoireEvents
import Testing

@testable import Grimoire

@MainActor
struct ImageCacheSectionModelTests {
    /// 3.25 MiB in two files.
    static let sizes = [2_097_152, 1_310_720]

    private func model(images: ScratchFolder, log: EventLog) throws -> (ImageCacheSectionModel, AppModel) {
        for (index, size) in Self.sizes.enumerated() {
            try Data(count: size).write(to: images.url.appending(path: "image-\(index).jpg"))
        }
        let app = AppModel(
            catalog: { throw Fixture.Failure() }, userDatabase: { throw Fixture.Failure() }, eventLog: { log },
            refreshTransport: StubTransport(), networkStatus: FixedNetworkStatus(available: false), imageDirectory: images.url)
        return (ImageCacheSectionModel(appModel: app), app)
    }

    @Test func aConfirmedClearRecordsOneImageCacheCleared() async throws {
        let images = try ScratchFolder()
        let log = try Fixture.eventLog()
        let (model, _) = try model(images: images, log: log)
        await model.load()
        #expect(model.size == 3_407_872)

        model.requestClear()
        #expect(model.confirmingClear)
        await model.confirmClear()
        #expect(!model.confirmingClear)
        #expect(model.size == 0)
        #expect(try FileManager.default.contentsOfDirectory(atPath: images.url.path).isEmpty)
        let events = try await Fixture.events(log)
        #expect(events.map(\.name) == ["image_cache_cleared"])
        #expect(try Fixture.payload(try #require(events.first))["removed_mb"] as? Int == 3)
    }

    @Test func aCancelledClearRecordsNothing() async throws {
        let images = try ScratchFolder()
        let log = try Fixture.eventLog()
        let (model, _) = try model(images: images, log: log)
        await model.load()
        model.requestClear()
        model.cancelClear()
        #expect(!model.confirmingClear)
        #expect(model.size == 3_407_872)
        #expect(try FileManager.default.contentsOfDirectory(atPath: images.url.path).count == 2)
        #expect(try await Fixture.events(log).isEmpty)
    }

    @Test func removedMegabytesRoundToTheNearestMebibyte() {
        #expect(ImageCacheSectionModel.removedMegabytes(0) == 0)
        #expect(ImageCacheSectionModel.removedMegabytes(524_287) == 0)
        #expect(ImageCacheSectionModel.removedMegabytes(524_288) == 1)
        #expect(ImageCacheSectionModel.removedMegabytes(314_572_800) == 300)
    }
}
