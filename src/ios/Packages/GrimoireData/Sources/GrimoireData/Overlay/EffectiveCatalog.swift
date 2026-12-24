// The one source of a print's current values (change add-ios-catalog-and-collection,
// Decision 9): the bundled catalog merged with the refreshed overlay in user.sqlite.
// Valuation, finish validation, card detail, and scanning read prints through it.
import Foundation
import GRDB

/// A catalog print with its refreshed values applied.
public struct EffectivePrint: Sendable, Equatable, Identifiable {
    public var id: UUID { base.id }
    public let base: CatalogPrint                  // identity: name, set, number, Oracle id
    public let prices: CatalogPrices               // overlay's when applied, else base's
    public let availableFinishes: [Finish]         // nonfoil, foil, etched order; empty when none declared
    public let imageFront: URL?, imageBack: URL?
    public let pricesAsOf: Date
    public let refreshState: PrintRefreshState

    /// The first available finish, else `.nonfoil`.
    public var defaultFinish: Finish { availableFinishes.first ?? .nonfoil }

    /// Whether a copy may have `finish`: any concrete finish when none is declared, never `unknown`.
    public func offers(_ finish: Finish) -> Bool {
        finish != .unknown && (availableFinishes.isEmpty || availableFinishes.contains(finish))
    }

    /// The face's image at `size`, from the effective image links, as `CatalogPrint.imageURL` does.
    public func imageURL(_ size: CatalogImageSize, back: Bool = false) -> URL? {
        guard let normal = back ? imageBack : imageFront else { return nil }
        if size == .normal { return normal }
        guard var components = URLComponents(url: normal, resolvingAgainstBaseURL: false),
              let segment = components.percentEncodedPath.range(of: "/normal/")
        else { return nil }
        components.percentEncodedPath.replaceSubrange(segment, with: "/\(size.rawValue)/")
        return components.url
    }

    /// Applies `overlay` to `base` when it overrides the catalog: it then replaces the six prices,
    /// the finishes, and the images, nulls included.
    init(base: CatalogPrint, overlay: PrintOverlay?, sourceDate: Date) {
        self.base = base
        if let overlay = EffectiveCatalog.overriding(overlay, sourceDate: sourceDate) {
            prices = overlay.prices
            availableFinishes = overlay.availableFinishes
            imageFront = overlay.imageFront
            imageBack = overlay.imageBack
            pricesAsOf = overlay.fetchedAt
            refreshState = .refreshed(at: overlay.fetchedAt)
        } else {
            prices = base.prices
            availableFinishes = base.availableFinishes
            imageFront = base.imageFront
            imageBack = base.imageBack
            pricesAsOf = sourceDate
            // A current row that does not override is a `missing` one.
            refreshState = if let overlay, overlay.isCurrent(sourceDate: sourceDate) {
                .missingOnScryfall(checkedAt: overlay.fetchedAt)
            } else {
                .base
            }
        }
    }
}

public final class EffectiveCatalog: Sendable {
    /// How many ids one `IN (…)` read binds, unless a test sets another.
    static let defaultChunkSize = 500

    public let catalog: CatalogStore?
    private let user: UserDatabase?
    /// The catalog's `seed.source_updated_at`; the distant past when it cannot be read.
    let sourceDate: Date
    let chunkSize: Int

    /// A nil catalog resolves every print to nil; a nil user database gives the bundled values.
    public convenience init(catalog: CatalogStore?, user: UserDatabase?) {
        self.init(catalog: catalog, user: user, chunkSize: Self.defaultChunkSize)
    }

    /// Reads `chunkSize` ids per statement; tests use a small size to see the reads split.
    init(catalog: CatalogStore?, user: UserDatabase?, chunkSize: Int) {
        precondition(chunkSize > 0)
        self.catalog = catalog
        self.user = user
        self.chunkSize = chunkSize
        sourceDate = catalog.flatMap { Timestamp.date(from: $0.manifest.seed.sourceUpdatedAt) } ?? .distantPast
    }

    public var isCatalogAvailable: Bool { catalog != nil }

    /// The one rule for when an overlay row overrides the catalog, for every read of a print:
    /// the row when it is current and `present`, else nil. A `missing` row keeps the catalog's values.
    static func overriding(_ overlay: PrintOverlay?, sourceDate: Date) -> PrintOverlay? {
        guard let overlay, overlay.isCurrent(sourceDate: sourceDate), overlay.status == .present else { return nil }
        return overlay
    }

    /// The ids among `ids` that name a print in the catalog; empty when it is unavailable.
    public func existingPrintIDs(among ids: Set<UUID>) async throws -> Set<UUID> {
        guard let catalog else { return [] }
        return try await catalog.existingPrintIDs(among: ids)
    }

    public func print(id: UUID) async throws -> EffectivePrint? {
        guard let catalog, let base = try await catalog.catalogPrint(id: id) else { return nil }
        return try await merged([base]).first
    }

    /// The prints among `ids` that the catalog holds, by id, read in chunks.
    public func prints(ids: Set<UUID>) async throws -> [UUID: EffectivePrint] {
        guard let catalog, !ids.isEmpty else { return [:] }
        let texts = ids.map(Self.text)
        let bases = try await catalog.database.read { [chunkSize] db in
            var bases: [CatalogPrint] = []
            for start in stride(from: 0, to: texts.count, by: chunkSize) {
                let chunk = Array(texts[start..<min(start + chunkSize, texts.count)])
                let placeholders = Array(repeating: "?", count: chunk.count).joined(separator: ", ")
                bases += try Row.fetchAll(
                    db, sql: "\(Self.printSelect) WHERE p.id IN (\(placeholders))", arguments: StatementArguments(chunk)
                ).map(Self.printRecord)
            }
            return bases
        }
        return Dictionary(uniqueKeysWithValues: try await merged(bases).map { ($0.id, $0) })
    }

    /// The Oracle card's prints, in `CatalogStore.catalogPrints(oracleID:)` order.
    public func prints(oracleID: UUID) async throws -> [EffectivePrint] {
        guard let catalog else { return [] }
        return try await merged(catalog.catalogPrints(oracleID: oracleID))
    }

    /// `bases` with their overlay rows applied, in the same order.
    private func merged(_ bases: [CatalogPrint]) async throws -> [EffectivePrint] {
        guard !bases.isEmpty else { return [] }
        var overlays: [UUID: PrintOverlay] = [:]
        if let user {
            let texts = bases.map { Self.text($0.id) }
            overlays = try await user.writer.read { [chunkSize] db in
                try PrintOverlay.fetch(db, ids: texts, chunkSize: chunkSize)
            }
        }
        return bases.map { EffectivePrint(base: $0, overlay: overlays[$0.id], sourceDate: sourceDate) }
    }

    // MARK: Catalog rows

    // CatalogStore reads one print, or one card's or one set number's prints; a read by many
    // ids is this type's, through `CatalogStore.database`. These decode a row exactly as
    // CatalogStore does, which EffectiveCatalogTests checks print by print.

    private static let printSelect = """
        SELECT p.*, o.id AS oracle_id, s.name AS set_name
        FROM prints p
        JOIN oracle_cards o ON o.key = p.oracle_key
        JOIN sets s ON s.code = p.set_code
        """

    static func text(_ id: UUID) -> String { id.uuidString.lowercased() }

    private static func uuid(_ text: String?) throws -> UUID {
        guard let text, let id = UUID(uuidString: text) else { throw CatalogStoreError.unreadable }
        return id
    }

    private static func decimal(_ text: String?) -> Decimal? {
        text.flatMap { Decimal(string: $0, locale: Locale(identifier: "en_US_POSIX")) }
    }

    private static func printRecord(_ row: Row) throws -> CatalogPrint {
        let finishes: [Finish] = [
            (row["has_nonfoil"] as Bool) ? .nonfoil : nil,
            (row["has_foil"] as Bool) ? .foil : nil,
            (row["has_etched"] as Bool) ? .etched : nil,
        ].compactMap { $0 }
        return CatalogPrint(
            id: try uuid(row["id"]), oracleID: try uuid(row["oracle_id"]), name: row["name"],
            setCode: row["set_code"], setName: row["set_name"], collectorNumber: row["collector_number"], lang: row["lang"],
            releasedAt: row["released_at"], rarity: row["rarity"], layout: row["layout"], artist: row["artist"],
            availableFinishes: finishes,
            promo: row["promo"], digital: row["digital"], fullArt: row["full_art"], frame: row["frame"],
            borderColor: row["border_color"],
            prices: CatalogPrices(
                usd: decimal(row["price_usd"]), usdFoil: decimal(row["price_usd_foil"]),
                usdEtched: decimal(row["price_usd_etched"]), eur: decimal(row["price_eur"]),
                eurFoil: decimal(row["price_eur_foil"]), tix: decimal(row["price_tix"])),
            imageStatus: row["image_status"],
            imageFront: (row["image_front"] as String?).flatMap(URL.init(string:)),
            imageBack: (row["image_back"] as String?).flatMap(URL.init(string:)))
    }
}
