// What a card image loads (change add-ios-catalog-and-collection, Decision 6, and the
// whole-change review's fix B12): the disk cache's bytes whether or not the phone is online;
// with nothing cached, a download when online and, offline, no request at all and the
// placeholder's "Image not downloaded.". A print thumbnail's `.compact` placeholder has no text
// (change add-ios-symbol-and-print-images, Decision 5).
import Foundation
import GrimoireData
import Testing
import UIKit

@testable import Grimoire

@MainActor
struct CardImageViewTests {
    let url = URL(string: "https://cards.scryfall.io/normal/front/a/b/\(UUID().uuidString.lowercased()).jpg")!

    private func cache(_ folder: ScratchFolder, _ transport: StubTransport) -> CardImageCache {
        CardImageCache(directory: folder.url, transport: transport, appVersion: Fixture.marketingVersion)
    }

    @Test func offlineWithNothingCachedIsNotDownloadedAndSendsNothing() async throws {
        let folder = try ScratchFolder()
        let transport = StubTransport(.unexpected)
        let images = cache(folder, transport)
        let fetched = await CardImageView.fetch(url, images: images, network: FixedNetworkStatus(available: false))
        #expect(fetched == .notDownloaded)
        #expect(transport.requests.isEmpty)
        #expect(CardImageView.notDownloaded == "Image not downloaded.")
    }

    @Test func aCachedImageShowsOffline() async throws {
        let folder = try ScratchFolder()
        _ = await cache(folder, StubTransport()).data(for: url)          // stores it
        let transport = StubTransport(.unexpected)
        let fetched = await CardImageView.fetch(url, images: cache(folder, transport), network: FixedNetworkStatus(available: false))
        #expect(fetched == .data(StubTransport.png))
        #expect(transport.requests.isEmpty)
    }

    @Test func onlineWithNothingCachedDownloads() async throws {
        let folder = try ScratchFolder()
        let transport = StubTransport()
        let fetched = await CardImageView.fetch(url, images: cache(folder, transport), network: FixedNetworkStatus(available: true))
        #expect(fetched == .data(StubTransport.png))
        #expect(transport.requests.map(\.url) == [url])
    }

    @Test func aCompactPlaceholderHasNoTextOnlineOrOffline() {
        #expect(CardImageView.placeholderLines(style: .compact, offline: false, name: "Lightning Bolt").isEmpty)
        #expect(CardImageView.placeholderLines(style: .compact, offline: true, name: "Lightning Bolt").isEmpty)
    }

    @Test func aFullPlaceholderNamesTheCardAndOfflineSaysTheImageIsNotDownloaded() {
        #expect(CardImageView.placeholderLines(style: .full, offline: false, name: "Lightning Bolt") == ["Lightning Bolt"])
        #expect(CardImageView.placeholderLines(style: .full, offline: true, name: "Lightning Bolt")
            == ["Lightning Bolt", "Image not downloaded."])
    }

    /// Tests that count image requests empty the shared memory first, so an image an earlier
    /// test decoded is fetched again.
    @Test func theDecodedImageMemoryCanBeEmptied() {
        let memory = DecodedImageMemory()
        let image = UIGraphicsImageRenderer(size: CGSize(width: 2, height: 2)).image { _ in }
        memory.insert(image, for: url)
        #expect(memory.image(for: url) != nil)
        memory.removeAll()
        #expect(memory.image(for: url) == nil)
    }
}
