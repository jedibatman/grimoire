// Synthetic Scryfall `/cards/collection` answers (change add-ios-catalog-and-collection,
// Decision 7), as Swift string constants so the test target needs no resources. Every card,
// id, price, and link is invented; none of it is Scryfall's text.
import Foundation

enum ScryfallFixtures {
    /// One answer: its status, headers, and body text.
    struct Answer: Sendable {
        let status: Int
        let headers: [String: String]
        let body: String
    }

    static let singleFaced = UUID(uuidString: "5c1b2c3d-0000-4000-8000-000000000001")!
    static let doubleFaced = UUID(uuidString: "5c1b2c3d-0000-4000-8000-000000000002")!
    static let nullPrices = UUID(uuidString: "5c1b2c3d-0000-4000-8000-000000000003")!
    static let foilOnly = UUID(uuidString: "5c1b2c3d-0000-4000-8000-000000000004")!
    static let malformedPrice = UUID(uuidString: "5c1b2c3d-0000-4000-8000-000000000005")!
    static let unrequested = UUID(uuidString: "5c1b2c3d-0000-4000-8000-000000000006")!
    static let notFoundFirst = UUID(uuidString: "5c1b2c3d-0000-4000-8000-000000000007")!
    static let notFoundSecond = UUID(uuidString: "5c1b2c3d-0000-4000-8000-000000000008")!

    /// The ids the collection answer was asked for (every one except `unrequested`).
    static let requested = [singleFaced, doubleFaced, nullPrices, foilOnly, malformedPrice, notFoundFirst, notFoundSecond]

    /// A list holding a single-faced card, a double-faced card with face images, a card with
    /// null prices, a foil-only card, a card with malformed prices, a card nobody asked for,
    /// and two `not_found` identifiers.
    static let collection = Answer(status: 200, headers: ["Content-Type": "application/json; charset=utf-8"], body: """
        {
          "object": "list",
          "not_found": [
            { "id": "5c1b2c3d-0000-4000-8000-000000000007" },
            { "id": "5c1b2c3d-0000-4000-8000-000000000008" }
          ],
          "data": [
            {
              "object": "card",
              "id": "5c1b2c3d-0000-4000-8000-000000000001",
              "name": "Quillback Tern",
              "layout": "normal",
              "finishes": ["nonfoil", "foil"],
              "image_status": "highres_scan",
              "image_uris": {
                "small": "https://cards.example.test/small/front/5/c/5c1b2c3d-0000-4000-8000-000000000001.jpg?1700000001",
                "normal": "https://cards.example.test/normal/front/5/c/5c1b2c3d-0000-4000-8000-000000000001.jpg?1700000001",
                "large": "https://cards.example.test/large/front/5/c/5c1b2c3d-0000-4000-8000-000000000001.jpg?1700000001"
              },
              "prices": { "usd": "0.25", "usd_foil": "1.10", "usd_etched": null, "eur": "0.20", "eur_foil": "0.95", "tix": "0.03" }
            },
            {
              "object": "card",
              "id": "5c1b2c3d-0000-4000-8000-000000000002",
              "name": "Lantern Moth // Ashen Wing",
              "layout": "transform",
              "finishes": ["nonfoil"],
              "image_status": "lowres",
              "card_faces": [
                {
                  "object": "card_face",
                  "name": "Lantern Moth",
                  "image_uris": { "normal": "https://cards.example.test/normal/front/5/c/5c1b2c3d-0000-4000-8000-000000000002.jpg?1700000002" }
                },
                {
                  "object": "card_face",
                  "name": "Ashen Wing",
                  "image_uris": { "normal": "https://cards.example.test/normal/back/5/c/5c1b2c3d-0000-4000-8000-000000000002.jpg?1700000002" }
                }
              ],
              "prices": { "usd": "3.40", "usd_foil": null, "usd_etched": null, "eur": "2.80", "eur_foil": null, "tix": null }
            },
            {
              "object": "card",
              "id": "5c1b2c3d-0000-4000-8000-000000000003",
              "name": "Dusty Ledger",
              "layout": "normal",
              "finishes": ["nonfoil"],
              "image_status": "missing",
              "prices": { "usd": null, "usd_foil": null, "usd_etched": null, "eur": null, "eur_foil": null, "tix": null }
            },
            {
              "object": "card",
              "id": "5c1b2c3d-0000-4000-8000-000000000004",
              "name": "Gilded Oath",
              "layout": "normal",
              "finishes": ["foil"],
              "image_status": "highres_scan",
              "image_uris": { "normal": "https://cards.example.test/normal/front/5/c/5c1b2c3d-0000-4000-8000-000000000004.jpg?1700000004" },
              "prices": { "usd": null, "usd_foil": "4.10", "usd_etched": null, "eur": null, "eur_foil": "3.75", "tix": null }
            },
            {
              "object": "card",
              "id": "5c1b2c3d-0000-4000-8000-000000000005",
              "name": "Crooked Abacus",
              "layout": "normal",
              "finishes": ["nonfoil", "etched"],
              "image_status": "highres_scan",
              "image_uris": { "normal": "https://cards.example.test/normal/front/5/c/5c1b2c3d-0000-4000-8000-000000000005.jpg?1700000005" },
              "prices": { "usd": "1.2.3", "usd_foil": "-0.50", "usd_etched": "7.00", "eur": "1e2", "eur_foil": " 2.00", "tix": "0.1x" }
            },
            {
              "object": "card",
              "id": "5c1b2c3d-0000-4000-8000-000000000006",
              "name": "Stray Envoy",
              "layout": "normal",
              "finishes": ["nonfoil"],
              "image_status": "highres_scan",
              "prices": { "usd": "9.99", "usd_foil": null, "usd_etched": null, "eur": null, "eur_foil": null, "tix": null }
            }
          ]
        }
        """)

    /// Scryfall asking the app to wait 5 seconds.
    static let rateLimited = Answer(status: 429, headers: ["Retry-After": "5", "Content-Type": "application/json"], body: """
        { "object": "error", "code": "rate_limited", "status": 429, "details": "Invented: too many requests." }
        """)

    /// A server error.
    static let serverError = Answer(status: 503, headers: ["Content-Type": "application/json"], body: """
        { "object": "error", "code": "unavailable", "status": 503, "details": "Invented: try again later." }
        """)

    /// A 200 whose body is not JSON.
    static let notJSON = Answer(status: 200, headers: ["Content-Type": "text/html"], body: """
        <html><body>Invented maintenance page</body></html>
        """)

    /// A `/cards/collection` list answering `cards` (each a nonfoil card priced `usd`) and
    /// naming `notFound` as not found.
    static func list(cards: [UUID], notFound: [UUID] = [], usd: String = "0.50") -> Answer {
        let data = cards.map { id in
            let text = id.uuidString.lowercased()
            return """
                {"object":"card","id":"\(text)","name":"Invented \(text.suffix(4))","finishes":["nonfoil"],\
                "image_status":"highres_scan",\
                "image_uris":{"normal":"https://cards.example.test/normal/front/\(text).jpg?1"},\
                "prices":{"usd":"\(usd)","usd_foil":null,"usd_etched":null,"eur":null,"eur_foil":null,"tix":null}}
                """
        }
        let missing = notFound.map { #"{"id":"\#($0.uuidString.lowercased())"}"# }
        return Answer(
            status: 200, headers: ["Content-Type": "application/json"],
            body: #"{"object":"list","not_found":[\#(missing.joined(separator: ","))],"data":[\#(data.joined(separator: ","))]}"#)
    }
}
