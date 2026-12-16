// The one way GrimoireData reaches Scryfall (change add-ios-catalog-and-collection, Decision 19):
// the refresher and the image cache send every request through it, so tests use a stub.
import Foundation

public protocol ScryfallTransport: Sendable {
    func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse)
}
