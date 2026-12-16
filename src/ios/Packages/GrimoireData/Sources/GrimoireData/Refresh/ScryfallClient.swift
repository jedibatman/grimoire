// Scryfall's `/cards/collection` endpoint (change add-ios-catalog-and-collection, Decision 7):
// one request for 1 to 75 print ids, with the app's User-Agent and nothing personal, and the
// answer sorted into what the refresher does next. Spacing and retries are the caller's.
import Foundation

/// What one `/cards/collection` request came to.
enum ScryfallResult: Sendable, Equatable {
    /// The list: the requested cards it holds and the requested ids it names as not found.
    case collection(cards: [ScryfallCard], notFound: [UUID])
    /// `429`: wait `Retry-After` seconds (clamped to 1–600), or 60 without one.
    case rateLimited(retryAfter: Duration)
    /// `5xx`, a timeout, or a connection error.
    case retryable
    /// Any other status, or a body that is not the expected list.
    case failed
}

struct ScryfallClient: Sendable {
    static let endpoint = URL(string: "https://api.scryfall.com/cards/collection")!
    static let maxIdentifiers = 75
    static let timeout: TimeInterval = 30
    static let defaultRetryAfter = 60
    static let retryAfterRange = 1...600

    private let transport: any ScryfallTransport
    private let userAgent: String

    init(transport: any ScryfallTransport, appVersion: String) {
        self.transport = transport
        userAgent = "Grimoire-iOS/\(appVersion)"
    }

    /// Whether `ids` may be one request: 1 to 75 ids.
    static func isValidBatch(_ ids: [UUID]) -> Bool { (1...maxIdentifiers).contains(ids.count) }

    /// The `POST` for `ids`, which must be a valid batch.
    func request(for ids: [UUID]) -> URLRequest {
        precondition(Self.isValidBatch(ids), "a /cards/collection request holds 1 to 75 ids, not \(ids.count)")
        var request = URLRequest(url: Self.endpoint, timeoutInterval: Self.timeout)
        request.httpMethod = "POST"
        request.setValue(userAgent, forHTTPHeaderField: "User-Agent")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        let identifiers = ids.map { #"{"id":"\#($0.uuidString.lowercased())"}"# }.joined(separator: ",")
        request.httpBody = Data(#"{"identifiers":[\#(identifiers)]}"#.utf8)
        return request
    }

    /// Sends one request for `ids` (a precondition: 1 to 75) and classifies the answer.
    /// Throws only `CancellationError`, when the task or the request was cancelled.
    func fetch(_ ids: [UUID]) async throws -> ScryfallResult {
        let request = request(for: ids)
        let body: Data, response: HTTPURLResponse
        do {
            (body, response) = try await transport.send(request)
        } catch let error as URLError where error.code == .cancelled {
            throw CancellationError()
        } catch is CancellationError {
            throw CancellationError()
        } catch {
            if Task.isCancelled { throw CancellationError() }
            return .retryable
        }
        switch response.statusCode {
        case 200..<300:
            return Self.parse(body, requested: Set(ids)) ?? .failed
        case 429:
            let header = response.value(forHTTPHeaderField: "Retry-After")
            let seconds = header.flatMap { Int($0.trimmingCharacters(in: .whitespaces)) } ?? Self.defaultRetryAfter
            let clamped = min(max(seconds, Self.retryAfterRange.lowerBound), Self.retryAfterRange.upperBound)
            return .rateLimited(retryAfter: .seconds(clamped))
        case 500..<600:
            return .retryable
        default:
            return .failed
        }
    }

    /// The list's requested cards and not-found ids; nil when the body is not a list.
    static func parse(_ body: Data, requested: Set<UUID>) -> ScryfallResult? {
        guard let object = try? JSONSerialization.jsonObject(with: body) as? [String: Any],
              object["object"] as? String == "list",
              let data = object["data"] as? [Any]
        else { return nil }
        let cards = data.compactMap { ($0 as? [String: Any]).flatMap(ScryfallCard.init(json:)) }
            .filter { requested.contains($0.id) }
        let notFound = ((object["not_found"] as? [Any]) ?? []).compactMap { entry -> UUID? in
            ((entry as? [String: Any])?["id"] as? String).flatMap(UUID.init(uuidString:))
        }.filter { requested.contains($0) }
        return .collection(cards: cards, notFound: notFound)
    }
}
