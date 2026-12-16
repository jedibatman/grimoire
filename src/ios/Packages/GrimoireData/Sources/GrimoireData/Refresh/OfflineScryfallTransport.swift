// A transport with no network (change add-ios-catalog-and-collection, Decision 19): the UI
// test switch passes it to the refresher and the image cache, so no UI test reaches Scryfall.
import Foundation

public struct OfflineScryfallTransport: ScryfallTransport {
    public init() {}

    /// Always throws `URLError(.notConnectedToInternet)`.
    public func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        throw URLError(.notConnectedToInternet)
    }
}
