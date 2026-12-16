// The Scryfall `/cards/collection` client (change add-ios-catalog-and-collection, Decision 7):
// the request it builds, how it reads an answer, and how it classifies a failure. Every
// answer comes from a stub transport; nothing touches the network.
import Foundation
import Synchronization
import Testing
@testable import GrimoireData

struct ScryfallClientTests {
    /// Answers every request with the given fixture (or throws the given error) and keeps the requests.
    final class StubTransport: ScryfallTransport {
        private let sent = Mutex<[URLRequest]>([])
        private let reply: @Sendable (URLRequest) throws -> ScryfallFixtures.Answer

        init(_ reply: @escaping @Sendable (URLRequest) throws -> ScryfallFixtures.Answer) { self.reply = reply }
        convenience init(_ answer: ScryfallFixtures.Answer) { self.init { _ in answer } }

        var requests: [URLRequest] { sent.withLock { $0 } }

        func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
            sent.withLock { $0.append(request) }
            let answer = try reply(request)
            let response = HTTPURLResponse(
                url: request.url!, statusCode: answer.status, httpVersion: "HTTP/1.1", headerFields: answer.headers)!
            return (Data(answer.body.utf8), response)
        }
    }

    private static func ids(_ count: Int) -> [UUID] {
        (1...max(count, 1)).prefix(count).map { UUID(uuidString: String(format: "6c1b2c3d-0000-4000-8000-%012ld", $0))! }
    }

    private static func client(_ transport: any ScryfallTransport) -> ScryfallClient {
        ScryfallClient(transport: transport, appVersion: "1.2.3")
    }

    /// The identifiers the request's body names, in order.
    private static func bodyIDs(_ request: URLRequest) throws -> [String] {
        let body = try #require(request.httpBody)
        let object = try #require(try JSONSerialization.jsonObject(with: body) as? [String: Any])
        #expect(object.keys.sorted() == ["identifiers"])
        let identifiers = try #require(object["identifiers"] as? [[String: Any]])
        return try identifiers.map { entry in
            #expect(entry.keys.sorted() == ["id"])
            return try #require(entry["id"] as? String)
        }
    }

    // MARK: The request

    @Test func requestIsAPostToTheEndpointWithTheThreeHeadersAndExactlyTheGivenIDs() async throws {
        let transport = StubTransport(ScryfallFixtures.list(cards: []))
        let ids = Self.ids(75)
        _ = try await Self.client(transport).fetch(ids)

        let request = try #require(transport.requests.first)
        #expect(transport.requests.count == 1)
        #expect(request.httpMethod == "POST")
        #expect(request.url?.absoluteString == "https://api.scryfall.com/cards/collection")
        #expect(request.allHTTPHeaderFields == [
            "User-Agent": "Grimoire-iOS/1.2.3",
            "Accept": "application/json",
            "Content-Type": "application/json",
        ])
        #expect(request.timeoutInterval == 30)
        #expect(try Self.bodyIDs(request) == ids.map { $0.uuidString.lowercased() })
    }

    @Test func aBatchHoldsOneTo75IDs() {
        #expect(ScryfallClient.isValidBatch(Self.ids(1)))
        #expect(ScryfallClient.isValidBatch(Self.ids(75)))
        #expect(!ScryfallClient.isValidBatch(Self.ids(76)))
        #expect(!ScryfallClient.isValidBatch([]))
    }

    #if os(macOS)
    /// Exit tests run only on macOS (`swift test`); the simulator run checks the rule above.
    @Test func moreThan75IDsIsAProgrammingErrorAndNeverSent() async {
        await #expect(processExitsWith: .failure) {
            let transport = ScryfallClientTests.StubTransport(ScryfallFixtures.list(cards: []))
            let ids = (1...76).map { UUID(uuidString: String(format: "6c1b2c3d-0000-4000-8000-%012ld", $0))! }
            _ = try? await ScryfallClient(transport: transport, appVersion: "1.2.3").fetch(ids)
        }
    }
    #endif

    // MARK: Reading the list

    private static func collectionCards() async throws -> (cards: [UUID: ScryfallCard], notFound: [UUID], result: ScryfallResult) {
        let transport = StubTransport(ScryfallFixtures.collection)
        let result = try await Self.client(transport).fetch(ScryfallFixtures.requested)
        guard case let .collection(cards, notFound) = result else {
            Issue.record("expected a collection, got \(result)")
            return ([:], [], result)
        }
        return (Dictionary(uniqueKeysWithValues: cards.map { ($0.id, $0) }), notFound, result)
    }

    @Test func aSingleFacedCardHasItsSixPricesAsDecimalsItsFinishesAndItsFrontImage() async throws {
        let card = try #require(try await Self.collectionCards().cards[ScryfallFixtures.singleFaced])
        #expect(card.prices == CatalogPrices(
            usd: Decimal(string: "0.25"), usdFoil: Decimal(string: "1.10"), usdEtched: nil,
            eur: Decimal(string: "0.20"), eurFoil: Decimal(string: "0.95"), tix: Decimal(string: "0.03")))
        #expect(card.priceTexts == ["0.25", "1.10", nil, "0.20", "0.95", "0.03"])
        #expect((card.hasNonfoil, card.hasFoil, card.hasEtched) == (true, true, false))
        #expect(card.imageStatus == "highres_scan")
        #expect(card.imageFront == "https://cards.scryfall.io/normal/front/5/c/5c1b2c3d-0000-4000-8000-000000000001.jpg?1700000001")
        #expect(card.imageBack == nil)
    }

    @Test func aDoubleFacedCardTakesItsFaceImagesFrontAndBack() async throws {
        let card = try #require(try await Self.collectionCards().cards[ScryfallFixtures.doubleFaced])
        #expect(card.imageFront == "https://cards.scryfall.io/normal/front/5/c/5c1b2c3d-0000-4000-8000-000000000002.jpg?1700000002")
        #expect(card.imageBack == "https://cards.scryfall.io/normal/back/5/c/5c1b2c3d-0000-4000-8000-000000000002.jpg?1700000002")
        #expect(card.imageStatus == "lowres")
        #expect(card.prices.usd == Decimal(string: "3.40"))
    }

    @Test func onlyHTTPSImageLinksOnCardsScryfallIOAreKept() throws {
        func card(front: String, back: String) throws -> ScryfallCard {
            try #require(ScryfallCard(json: [
                "id": "5c1b2c3d-0000-4000-8000-000000000009",
                "finishes": ["nonfoil"],
                "prices": ["usd": "0.40"],
                "card_faces": [["image_uris": ["normal": front]], ["image_uris": ["normal": back]]],
            ]))
        }
        let kept = try card(front: "https://cards.scryfall.io/normal/front/a.jpg?1", back: "https://cards.scryfall.io/normal/back/a.jpg?1")
        #expect(kept.imageFront == "https://cards.scryfall.io/normal/front/a.jpg?1")
        #expect(kept.imageBack == "https://cards.scryfall.io/normal/back/a.jpg?1")

        // Another host, plain http, a look-alike host, and text that is no URL: nil, and the card still parses.
        for (front, back) in [
            ("https://images.example.test/normal/front/a.jpg", "http://cards.scryfall.io/normal/back/a.jpg"),
            ("https://cards.scryfall.io.example.test/a.jpg", "not a link"),
        ] {
            let refused = try card(front: front, back: back)
            #expect(refused.imageFront == nil && refused.imageBack == nil)
            #expect(refused.prices.usd == Decimal(string: "0.40") && refused.hasNonfoil)
        }
        let topLevel = try #require(ScryfallCard(json: [
            "id": "5c1b2c3d-0000-4000-8000-000000000009",
            "image_uris": ["normal": "https://images.example.test/normal/front/a.jpg"],
        ]))
        #expect(topLevel.imageFront == nil)
    }

    @Test func nullPricesAreNilAndAFoilOnlyCardOffersOnlyFoil() async throws {
        let cards = try await Self.collectionCards().cards
        let empty = try #require(cards[ScryfallFixtures.nullPrices])
        #expect(empty.prices == CatalogPrices(usd: nil, usdFoil: nil, usdEtched: nil, eur: nil, eurFoil: nil, tix: nil))
        #expect(empty.priceTexts == [nil, nil, nil, nil, nil, nil])
        #expect(empty.imageFront == nil && empty.imageBack == nil)
        #expect(empty.imageStatus == "missing")

        let foil = try #require(cards[ScryfallFixtures.foilOnly])
        #expect((foil.hasNonfoil, foil.hasFoil, foil.hasEtched) == (false, true, false))
        #expect(foil.prices.usdFoil == Decimal(string: "4.10"))
        #expect(foil.prices.usd == nil)
    }

    @Test func aPriceThatIsNotANonNegativeDecimalIsNil() async throws {
        let card = try #require(try await Self.collectionCards().cards[ScryfallFixtures.malformedPrice])
        // "1.2.3", "-0.50", "7.00", "1e2", " 2.00", "0.1x"
        #expect(card.priceTexts == [nil, nil, "7.00", nil, nil, nil])
        #expect(card.prices == CatalogPrices(usd: nil, usdFoil: nil, usdEtched: Decimal(string: "7.00"), eur: nil, eurFoil: nil, tix: nil))
        #expect((card.hasNonfoil, card.hasFoil, card.hasEtched) == (true, false, true))
    }

    @Test func anUnrequestedCardIsDroppedAndNotFoundIDsAreReturned() async throws {
        let answer = try await Self.collectionCards()
        #expect(Set(answer.cards.keys) == [
            ScryfallFixtures.singleFaced, ScryfallFixtures.doubleFaced, ScryfallFixtures.nullPrices,
            ScryfallFixtures.foilOnly, ScryfallFixtures.malformedPrice,
        ])
        #expect(answer.notFound == [ScryfallFixtures.notFoundFirst, ScryfallFixtures.notFoundSecond])
    }

    @Test func aNotFoundIDThatWasNotRequestedIsDropped() async throws {
        let transport = StubTransport(ScryfallFixtures.collection)
        let asked = [ScryfallFixtures.singleFaced, ScryfallFixtures.notFoundFirst]
        let result = try await Self.client(transport).fetch(asked)
        guard case let .collection(cards, notFound) = result else {
            Issue.record("expected a collection, got \(result)")
            return
        }
        #expect(cards.map(\.id) == [ScryfallFixtures.singleFaced])
        #expect(notFound == [ScryfallFixtures.notFoundFirst])
    }

    // MARK: Failures

    @Test func a429WaitsItsRetryAfterClampedTo1Through600OrElse60Seconds() async throws {
        #expect(try await Self.client(StubTransport(ScryfallFixtures.rateLimited)).fetch(Self.ids(1)) == .rateLimited(retryAfter: .seconds(5)))
        for (header, seconds) in [(nil, 60), ("0", 1), ("9999", 600), ("soon", 60), ("600", 600), ("1", 1)] as [(String?, Int64)] {
            let answer = ScryfallFixtures.Answer(
                status: 429, headers: header.map { ["Retry-After": $0] } ?? [:], body: ScryfallFixtures.rateLimited.body)
            let result = try await Self.client(StubTransport(answer)).fetch(Self.ids(1))
            #expect(result == .rateLimited(retryAfter: .seconds(seconds)), "Retry-After \(header ?? "absent")")
        }
    }

    @Test func serverErrorsTimeoutsAndConnectionErrorsAreRetryable() async throws {
        #expect(try await Self.client(StubTransport(ScryfallFixtures.serverError)).fetch(Self.ids(1)) == .retryable)
        let serverFault = ScryfallFixtures.Answer(status: 500, headers: [:], body: "")
        #expect(try await Self.client(StubTransport(serverFault)).fetch(Self.ids(1)) == .retryable)
        for code in [URLError.Code.timedOut, .notConnectedToInternet, .networkConnectionLost, .cannotConnectToHost] {
            let transport = StubTransport { _ in throw URLError(code) }
            #expect(try await Self.client(transport).fetch(Self.ids(1)) == .retryable, "\(code)")
        }
    }

    @Test func anyOtherStatusOrABodyThatIsNotTheListFails() async throws {
        for status in [400, 403, 404, 302] {
            let answer = ScryfallFixtures.Answer(status: status, headers: [:], body: ScryfallFixtures.collection.body)
            #expect(try await Self.client(StubTransport(answer)).fetch(Self.ids(1)) == .failed, "status \(status)")
        }
        #expect(try await Self.client(StubTransport(ScryfallFixtures.notJSON)).fetch(Self.ids(1)) == .failed)
        for body in [#"{"object":"error"}"#, #"{"object":"list"}"#, #"{"object":"list","data":{}}"#, "[]"] {
            let answer = ScryfallFixtures.Answer(status: 200, headers: [:], body: body)
            #expect(try await Self.client(StubTransport(answer)).fetch(Self.ids(1)) == .failed, "\(body)")
        }
    }

    @Test func cancellationIsThrownNotClassified() async throws {
        for error in [CancellationError() as any Error, URLError(.cancelled)] {
            let transport = StubTransport { _ in throw error }
            await #expect(throws: CancellationError.self) {
                _ = try await Self.client(transport).fetch(Self.ids(1))
            }
        }
    }
}
