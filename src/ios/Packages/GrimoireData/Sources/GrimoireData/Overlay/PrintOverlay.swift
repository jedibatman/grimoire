// A print's refreshed values, one row of catalog_print_overlay (migration 0010; change
// add-ios-catalog-and-collection, Decisions 9 and 10), and the rule that decides whether they
// apply. Only EffectiveCatalog reads the table; nothing else reads an overlay row.
import Foundation
import GRDB

/// Where a print's prices, finishes, and images come from.
public enum PrintRefreshState: Sendable, Equatable {
    case base                                // the bundled catalog's
    case refreshed(at: Date)                 // an overlay row fetched after the catalog's source date
    case missingOnScryfall(checkedAt: Date)  // Scryfall no longer lists it; the catalog's values are kept
}

/// One `catalog_print_overlay` row.
struct PrintOverlay: Sendable, Equatable {
    enum Status: String, Sendable { case present, missing }

    let printID: UUID
    let status: Status
    let fetchedAt: Date
    let availableFinishes: [Finish]          // in nonfoil, foil, etched order; empty for a missing row
    let prices: CatalogPrices
    let imageFront: URL?, imageBack: URL?

    /// Decodes a row; nil when its id, status, or `fetched_at` cannot be read, so the print
    /// keeps its catalog values.
    init?(row: Row) {
        guard let id = (row["print_id"] as String?).flatMap(UUID.init(uuidString:)),
              let status = (row["status"] as String?).flatMap(Status.init(rawValue:)),
              let fetchedAt = (row["fetched_at"] as String?).flatMap(Timestamp.date(from:))
        else { return nil }
        printID = id
        self.status = status
        self.fetchedAt = fetchedAt
        availableFinishes = [
            (row["has_nonfoil"] as Bool?) == true ? .nonfoil : nil,
            (row["has_foil"] as Bool?) == true ? .foil : nil,
            (row["has_etched"] as Bool?) == true ? .etched : nil,
        ].compactMap { $0 }
        prices = CatalogPrices(
            usd: Self.decimal(row["price_usd"]), usdFoil: Self.decimal(row["price_usd_foil"]),
            usdEtched: Self.decimal(row["price_usd_etched"]), eur: Self.decimal(row["price_eur"]),
            eurFoil: Self.decimal(row["price_eur_foil"]), tix: Self.decimal(row["price_tix"]))
        imageFront = (row["image_front"] as String?).flatMap(URL.init(string:))
        imageBack = (row["image_back"] as String?).flatMap(URL.init(string:))
    }

    /// A row counts only when it was fetched after the catalog's source date: a newer build
    /// retires every older row, whatever its status, without a write.
    func isCurrent(sourceDate: Date) -> Bool { fetchedAt > sourceDate }

    /// The overlay rows for `ids` (lower-case print id text), read `chunkSize` at a time.
    static func fetch(_ db: Database, ids: [String], chunkSize: Int) throws -> [UUID: PrintOverlay] {
        var overlays: [UUID: PrintOverlay] = [:]
        for start in stride(from: 0, to: ids.count, by: chunkSize) {
            let chunk = Array(ids[start..<min(start + chunkSize, ids.count)])
            let placeholders = Array(repeating: "?", count: chunk.count).joined(separator: ", ")
            for row in try Row.fetchAll(
                db, sql: "SELECT * FROM catalog_print_overlay WHERE print_id IN (\(placeholders))",
                arguments: StatementArguments(chunk))
            {
                if let overlay = PrintOverlay(row: row) { overlays[overlay.printID] = overlay }
            }
        }
        return overlays
    }

    private static func decimal(_ text: String?) -> Decimal? {
        text.flatMap { Decimal(string: $0, locale: Locale(identifier: "en_US_POSIX")) }
    }
}
