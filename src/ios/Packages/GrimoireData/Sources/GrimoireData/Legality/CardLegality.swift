// A card's legality as the web shows it (change improve-ios-card-detail, Decision 2): the web's
// 13 formats in its order, a row for each, the status words, and when the bundled catalog's
// legality can be trusted.
import Foundation

/// One format card detail lists.
public struct LegalityFormat: Sendable, Equatable {
    /// The catalog's name for the format, a key of `CatalogCard.legalities`.
    public let key: String
    public let label: String
}

/// A card's status in one format.
public struct LegalityRow: Sendable, Equatable, Identifiable {
    public let format: LegalityFormat
    public let status: Legality
    public var id: String { format.key }
}

/// Whether a card's stored legality can be shown.
public enum LegalityState: Sendable, Equatable {
    /// No gameplay print is released, so legality does not apply yet.
    case releasePending
    /// The catalog data is dated on or before the card's first release (`YYYY-MM-DD`), so its
    /// legality may still be Scryfall's placeholder from before the release.
    case refreshPending(firstRelease: String)
    case current
}

public enum CardLegality {
    /// The formats shown, in display order; the catalog's other formats are not shown.
    public static let formats: [LegalityFormat] = [
        LegalityFormat(key: "standard", label: "Standard"),
        LegalityFormat(key: "alchemy", label: "Alchemy"),
        LegalityFormat(key: "pioneer", label: "Pioneer"),
        LegalityFormat(key: "historic", label: "Historic"),
        LegalityFormat(key: "modern", label: "Modern"),
        LegalityFormat(key: "brawl", label: "Brawl"),
        LegalityFormat(key: "legacy", label: "Legacy"),
        LegalityFormat(key: "timeless", label: "Timeless"),
        LegalityFormat(key: "vintage", label: "Vintage"),
        LegalityFormat(key: "pauper", label: "Pauper"),
        LegalityFormat(key: "commander", label: "Commander"),
        LegalityFormat(key: "penny", label: "Penny"),
        LegalityFormat(key: "oathbreaker", label: "Oathbreaker"),
    ]

    /// A row for each of `formats`; a format `legalities` lacks is not legal.
    public static func rows(_ legalities: [String: Legality]) -> [LegalityRow] {
        formats.map { LegalityRow(format: $0, status: legalities[$0.key] ?? .notLegal) }
    }

    /// The state of a card whose first gameplay print came out on `firstRelease` (`YYYY-MM-DD`,
    /// nil when none has) in a catalog whose data is from `catalogDataAsOf` (the manifest's
    /// `YYYY-MM-DDTHH:MM:SSZ`). A release on the data's own UTC day counts as possibly missed.
    /// An unknown or unreadable data time gives `.current`.
    public static func state(firstRelease: String?, catalogDataAsOf: String?) -> LegalityState {
        guard let firstRelease else { return .releasePending }
        guard let catalogDataAsOf, Timestamp.date(from: catalogDataAsOf) != nil else { return .current }
        // The time is in UTC, so its first ten characters are its UTC date, and such dates
        // compare as text.
        return catalogDataAsOf.prefix(10) <= firstRelease ? .refreshPending(firstRelease: firstRelease) : .current
    }
}

extension Legality {
    /// The status as the web words it.
    public var displayText: String {
        switch self {
        case .legal: "Legal"
        case .notLegal: "Not legal"
        case .restricted: "Restricted"
        case .banned: "Banned"
        }
    }
}
