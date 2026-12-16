// The app's one real way to Scryfall (change add-ios-catalog-and-collection, Decision 7): an
// ephemeral URLSession that keeps no cookies, credentials, or response cache, with a
// 30-second request timeout and `Accept-Language: en` on every request, in place of the
// device's languages. The refresher and the image cache share one instance.
import Foundation

public struct URLSessionScryfallTransport: ScryfallTransport {
    let session: URLSession

    public init() {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.httpCookieStorage = nil
        configuration.httpShouldSetCookies = false
        configuration.httpCookieAcceptPolicy = .never
        configuration.urlCredentialStorage = nil
        configuration.urlCache = nil
        configuration.requestCachePolicy = .reloadIgnoringLocalCacheData
        configuration.timeoutIntervalForRequest = 30
        configuration.httpAdditionalHeaders = ["Accept-Language": "en"]
        session = URLSession(configuration: configuration)
    }

    /// Throws the session's error, or `URLError(.badServerResponse)` for an answer that is not HTTP.
    public func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        let (data, response) = try await session.data(for: request)
        guard let http = response as? HTTPURLResponse else { throw URLError(.badServerResponse) }
        return (data, http)
    }
}
