// Print thumbnails load only as their rows near the screen (change
// add-ios-symbol-and-print-images, Decision 5, task 5.6): card detail for Lightning Bolt, hosted
// in a phone-sized window with the network available, asks the image cache for the top image's
// `normal` image and the `small` images of the rows it builds, not all 79; scrolling halfway
// down asks for more. No request goes to the symbol host.
import Foundation
import GrimoireData
import SwiftUI
import Synchronization
import Testing
import UIKit

@testable import Grimoire

/// Counts requests to the card image host and answers each with a small JPEG; every other host
/// (the card's price refresh) is answered "not connected". Records the host of every request.
final class CountingImageTransport: ScryfallTransport {
    static let imageHost = "cards.scryfall.io"

    private let jpeg: Data
    private let sent = Mutex<[URL]>([])
    private let hosts = Mutex<[String]>([])

    init(jpeg: Data) { self.jpeg = jpeg }

    var imageURLs: [URL] { sent.withLock { $0 } }
    /// The host of every request, image or not, in order.
    var requestedHosts: [String] { hosts.withLock { $0 } }

    func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        hosts.withLock { $0.append(request.url?.host() ?? "") }
        guard let url = request.url, url.host() == Self.imageHost else { throw URLError(.notConnectedToInternet) }
        sent.withLock { $0.append(url) }
        guard let response = HTTPURLResponse(
            url: url, statusCode: 200, httpVersion: nil, headerFields: ["Content-Type": "image/jpeg"])
        else { throw URLError(.badURL) }
        return (jpeg, response)
    }
}

@MainActor
struct PrintThumbnailLoadingTests {
    /// Lightning Bolt's prints in the bundled catalog.
    static let boltPrints = 79
    /// The most image requests before scrolling: the top image and the rows a phone screen
    /// shows, with the few SwiftUI builds ahead of it, are far fewer.
    static let firstScreenRequests = 20

    static func jpeg() throws -> Data {
        let image = UIGraphicsImageRenderer(size: CGSize(width: 4, height: 4)).image { context in
            UIColor.gray.setFill()
            context.fill(CGRect(x: 0, y: 0, width: 4, height: 4))
        }
        return try #require(image.jpegData(compressionQuality: 0.5))
    }

    /// Waits until more than `floor` image requests were made and the count has not changed for
    /// 1 second, at most 10 seconds in all, and answers the count.
    static func settledCount(_ transport: CountingImageTransport, above floor: Int) async throws -> Int {
        let deadline = ContinuousClock.now + .seconds(10)
        var count = transport.imageURLs.count
        var since = ContinuousClock.now
        while ContinuousClock.now < deadline {
            try await Task.sleep(for: .milliseconds(100))
            let now = transport.imageURLs.count
            if now != count {
                count = now
                since = .now
            } else if count > floor, ContinuousClock.now - since >= .seconds(1) {
                return count
            }
        }
        Issue.record("The image request count did not settle above \(floor) in 10 seconds: \(count)")
        return count
    }

    static func scrollView(in view: UIView) -> UIScrollView? {
        if let scrollView = view as? UIScrollView { return scrollView }
        for subview in view.subviews {
            if let found = scrollView(in: subview) { return found }
        }
        return nil
    }

    @Test(.keyWindow) func thumbnailsLoadOnlyForRowsNearTheScreen() async throws {
        // An image an earlier test decoded would show from memory without a request.
        DecodedImageMemory.shared.removeAll()
        let folder = try ScratchFolder()
        let transport = CountingImageTransport(jpeg: try Self.jpeg())
        let appModel = AppModel(
            userDatabase: { try .inMemory() }, eventLog: { try Fixture.eventLog() },
            refreshTransport: transport, networkStatus: FixedNetworkStatus(available: true),
            imageDirectory: folder.url)
        await appModel.launch()
        let catalogSearch = try #require(appModel.catalogSearch)
        let effective = try #require(appModel.effectiveCatalog)
        let page = try await catalogSearch.search(text: "lightning bolt", filters: CatalogSearchFilters(), limit: 5)
        let bolt = try #require(page.rows.first { $0.name == "Lightning Bolt" })
        let prints = try await effective.prints(oracleID: bolt.oracleID)
        #expect(prints.count == Self.boltPrints)

        let scene = try #require(UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }.first)
        let window = UIWindow(windowScene: scene)
        window.frame = scene.effectiveGeometry.coordinateSpace.bounds
        let route = CardRoute(oracleID: bolt.oracleID, representativePrintID: nil, source: .search)
        let controller = UIHostingController(rootView: CardDetailView(appModel: appModel, route: route).environment(appModel))
        window.rootViewController = controller
        window.makeKeyAndVisible()
        defer { window.isHidden = true }

        let first = try await Self.settledCount(transport, above: 0)
        #expect(first <= Self.firstScreenRequests,
                "\(first) image requests before scrolling, of \(Self.boltPrints) prints: rows far below the screen loaded")
        let notSmall = transport.imageURLs.filter { !$0.path().contains("/small/") }
        #expect(notSmall.count == 1, "Requests other than small images: \(notSmall)")
        #expect(notSmall.allSatisfy { $0.path().contains("/normal/") }, "\(notSmall)")

        let scrollView = try #require(Self.scrollView(in: controller.view))
        // Halfway, not the end: the lazy stack guesses its height from the few rows it has built, and
        // the guess can be more than a screen too tall. A jump to that end shows no row, so nothing
        // loads and the guess is never corrected.
        scrollView.setContentOffset(CGPoint(x: 0, y: scrollView.contentSize.height / 2), animated: false)
        scrollView.layoutIfNeeded()
        let scrolled = try await Self.settledCount(transport, above: first)
        #expect(scrolled > first)
        #expect(transport.imageURLs.dropFirst(first).allSatisfy { $0.path().contains("/small/") })
        // Symbols are bundled: nothing asks Scryfall's symbol host.
        #expect(!transport.requestedHosts.isEmpty)
        #expect(!transport.requestedHosts.contains("svgs.scryfall.io"), "\(Set(transport.requestedHosts))")
    }
}
