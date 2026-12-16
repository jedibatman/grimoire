// One card object from Scryfall's `/cards/collection` answer (change
// add-ios-catalog-and-collection, Decision 7): the values a refresh stores in
// catalog_print_overlay, read the way change 1's catalog builder reads a card.
import Foundation

struct ScryfallCard: Sendable, Equatable {
    let id: UUID
    /// `usd`, `usd_foil`, `usd_etched`, `eur`, `eur_foil`, `tix`, as Scryfall sent them; nil
    /// when absent, null, or not a non-negative decimal.
    let priceTexts: [String?]
    let hasNonfoil: Bool, hasFoil: Bool, hasEtched: Bool
    let imageStatus: String?
    /// `image_uris.normal`, else the first face's; the second face's when faces carry images.
    /// A link that is not `https` on `cards.scryfall.io` is nil.
    let imageFront: String?, imageBack: String?

    static let priceKeys = ["usd", "usd_foil", "usd_etched", "eur", "eur_foil", "tix"]

    /// The six prices as exact decimals.
    var prices: CatalogPrices {
        let values = priceTexts.map { $0.flatMap(Self.decimal) }
        return CatalogPrices(usd: values[0], usdFoil: values[1], usdEtched: values[2],
                             eur: values[3], eurFoil: values[4], tix: values[5])
    }

    /// Reads a card object; nil when it has no readable `id`.
    init?(json: [String: Any]) {
        guard let id = (json["id"] as? String).flatMap(UUID.init(uuidString:)) else { return nil }
        self.id = id
        let prices = json["prices"] as? [String: Any]
        priceTexts = Self.priceKeys.map { key in (prices?[key] as? String).flatMap(Self.validPrice) }
        let finishes = (json["finishes"] as? [Any])?.compactMap { $0 as? String } ?? []
        hasNonfoil = finishes.contains("nonfoil")
        hasFoil = finishes.contains("foil")
        hasEtched = finishes.contains("etched")
        imageStatus = json["image_status"] as? String
        let faces = (json["card_faces"] as? [Any])?.compactMap { $0 as? [String: Any] } ?? []
        func normal(_ object: [String: Any]?) -> String? {
            guard let text = (object?["image_uris"] as? [String: Any])?["normal"] as? String,
                  let url = URL(string: text), CardImageCache.isScryfallImage(url)
            else { return nil }
            return text
        }
        imageFront = normal(json) ?? normal(faces.first)
        imageBack = faces.count > 1 ? normal(faces[1]) : nil
    }

    /// The text when it is a non-negative decimal (digits, then an optional point and
    /// digits) that `Decimal` reads; else nil.
    static func validPrice(_ text: String) -> String? {
        let parts = text.split(separator: ".", omittingEmptySubsequences: false)
        guard (1...2).contains(parts.count),
              parts.allSatisfy({ !$0.isEmpty && $0.utf8.allSatisfy { (UInt8(ascii: "0")...UInt8(ascii: "9")).contains($0) } }),
              decimal(text) != nil
        else { return nil }
        return text
    }

    private static func decimal(_ text: String) -> Decimal? {
        Decimal(string: text, locale: Locale(identifier: "en_US_POSIX"))
    }
}
