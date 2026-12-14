// The bundled catalog's value types (design, Interfaces): the manifest beside
// catalog.sqlite and the cards, prints, and sets read from it.
import Foundation

/// Decodes `catalog-manifest.json`.
public struct CatalogManifest: Codable, Sendable, Equatable {
    public struct Seed: Codable, Sendable, Equatable {
        public let generatedAt: String, sourceUpdatedAt: String
        public let manifestSHA256: String, cardsSHA256: String, setsSHA256: String, symbologySHA256: String

        private enum CodingKeys: String, CodingKey {
            case generatedAt = "generated_at", sourceUpdatedAt = "source_updated_at"
            case manifestSHA256 = "manifest_sha256", cardsSHA256 = "cards_sha256", setsSHA256 = "sets_sha256"
            case symbologySHA256 = "symbology_sha256"
        }
    }

    public struct Counts: Codable, Sendable, Equatable {
        public let oracleCards: Int, prints: Int, sets: Int, symbols: Int

        private enum CodingKeys: String, CodingKey {
            case oracleCards = "oracle_cards", prints, sets, symbols
        }
    }

    public let format: String, schemaVersion: Int, builderVersion: Int, schemaSHA256: String
    public let seed: Seed, counts: Counts
    public let sqliteVersion: String, catalogSHA256: String, catalogBytes: Int

    private enum CodingKeys: String, CodingKey {
        case format, schemaVersion = "schema_version", builderVersion = "builder_version", schemaSHA256 = "schema_sha256"
        case seed, counts
        case sqliteVersion = "sqlite_version", catalogSHA256 = "catalog_sha256", catalogBytes = "catalog_bytes"
    }
}

/// A print's six seed prices, exact decimals; nil when the seed has none.
public struct CatalogPrices: Sendable, Equatable { public let usd, usdFoil, usdEtched, eur, eurFoil, tix: Decimal? }

/// One face of a multi-face Oracle card.
public struct CatalogFace: Sendable, Equatable {
    public let index: Int, name: String
    public let manaCost, typeLine, oracleText, power, toughness, loyalty, defense: String?
}

/// One Oracle card.
public struct CatalogCard: Sendable, Equatable, Identifiable {
    public let id: UUID, name: String, layout: String
    public let manaCost: String?, manaValue: Double?, typeLine: String?, oracleText: String?
    public let power, toughness, loyalty, defense: String?
    public let colors: String, colorIdentity: String, keywords: [String]
    public let legalities: [String: Legality], reserved: Bool, printCount: Int
    public let faces: [CatalogFace]
}

public enum Legality: String, Sendable { case legal, notLegal = "not_legal", restricted, banned }

/// One Scryfall card (a printing).
public struct CatalogPrint: Sendable, Equatable, Identifiable {
    public let id: UUID, oracleID: UUID, name: String
    public let setCode: String, setName: String, collectorNumber: String, lang: String
    public let releasedAt: String?, rarity: String?, layout: String, artist: String?
    public let availableFinishes: [Finish]          // in nonfoil, foil, etched order; empty when none declared
    public let promo: Bool, digital: Bool, fullArt: Bool, frame: String?, borderColor: String?
    public let prices: CatalogPrices
    public let imageStatus: String?, imageFront: URL?, imageBack: URL?

    /// The face's image at `size`: the stored `normal` URL with its `/normal/` path segment
    /// replaced, as Scryfall publishes the other sizes. Nil when the print has no such image,
    /// or when its URL has no `/normal/` segment to replace.
    public func imageURL(_ size: CatalogImageSize, back: Bool = false) -> URL? {
        guard let normal = back ? imageBack : imageFront else { return nil }
        if size == .normal { return normal }
        guard var components = URLComponents(url: normal, resolvingAgainstBaseURL: false),
              let segment = components.percentEncodedPath.range(of: "/normal/")
        else { return nil }
        components.percentEncodedPath.replaceSubrange(segment, with: "/\(size.rawValue)/")
        return components.url
    }
}

public enum CatalogImageSize: String, Sendable { case small, normal, large }

public struct CatalogSet: Sendable, Equatable, Identifiable {
    public var id: String { code }
    public let code: String, name: String, setType: String?, releasedAt: String?
    public let parentSetCode: String?, cardCount: Int?, digital: Bool, iconSVGURL: URL?
}

public struct CatalogSearchHit: Sendable, Equatable { public let oracleID: UUID, name: String, typeLine: String? }
