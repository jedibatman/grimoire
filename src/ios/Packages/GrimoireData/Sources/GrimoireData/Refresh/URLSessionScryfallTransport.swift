// The app's one real way to Scryfall (change add-ios-catalog-and-collection, Decision 7): an
// ephemeral URLSession that keeps no cookies, credentials, or response cache, with a
// 30-second request timeout and `Accept-Language: en` on every request, in place of the
// device's languages. It follows a redirect only to `https` on `api.scryfall.com` or
// `cards.scryfall.io`; any other redirect answers as the 3xx it is. The refresher and the
// image cache share one instance.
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
        session = URLSession(configuration: configuration, delegate: RedirectGuard(), delegateQueue: nil)
    }

    /// Whether a redirect to `url` is followed: only `https` on Scryfall's two hosts.
    static func followsRedirect(to url: URL?) -> Bool {
        guard let url, url.scheme == "https", let host = url.host() else { return false }
        return host == "api.scryfall.com" || host == "cards.scryfall.io"
    }

    final class RedirectGuard: NSObject, URLSessionTaskDelegate, Sendable {
        func urlSession(
            _ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
            newRequest request: URLRequest
        ) async -> URLRequest? {
            URLSessionScryfallTransport.followsRedirect(to: request.url) ? request : nil
        }
    }

    /// Throws the session's error, or `URLError(.badServerResponse)` for an answer that is not HTTP.
    public func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        let (data, response) = try await session.data(for: request)
        guard let http = response as? HTTPURLResponse else { throw URLError(.badServerResponse) }
        return (data, http)
    }
}
