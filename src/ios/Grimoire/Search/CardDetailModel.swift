// Card detail's model (change add-ios-catalog-and-collection, Decisions 5, 8, 15, 16, and 19,
// and the spec's "Card Detail On The Phone"): the card's text, every print with its effective
// prices and the owner's copies of it, one price date with a warning past 7 days, and the full
// Add To Collection form. The top of the screen shows one print: the representative print until
// the reader taps another's row (change improve-ios-card-detail, Decision 1). The card's legality
// is the web's 13 formats, or why it is not shown (Decision 2). Opening the card queues its
// prints for a `view` refresh, records it in recently viewed, and records one card_viewed.
// Without the user database every print shows its bundled values and the screen offers no count
// and nothing to add.
import Foundation
import GrimoireCollection
import GrimoireData
import GrimoireEvents
import Observation

@MainActor @Observable
final class CardDetailModel {
    struct PriceLine: Equatable {
        let label: String
        let value: String
    }

    /// One face's text: the card itself for a single-faced card.
    struct Face: Equatable {
        let name: String
        let manaCost: String?
        let typeLine: String?
        let oracleText: String?
    }

    /// What the Legality section shows under its heading.
    enum LegalitySection: Equatable {
        /// `asOf` is "Catalog data as of {date}."; nil when the date is unknown.
        case list(rows: [LegalityRow], asOf: String?)
        /// Why the list is not shown.
        case pending(String)
    }

    static let legalityHeading = "Legality"
    static let shownTag = "Shown"
    static let noPrice = "No Price"
    static let outOfDate = "Prices may be out of date."
    static let notListed = "Scryfall no longer lists this printing."
    /// Prices older than this before now are out of date.
    static let priceAgeLimit: TimeInterval = 7 * 24 * 60 * 60
    static let addToCollectionToastKey = "add-to-collection"

    let oracleID: UUID
    let source: CardViewed.Source

    private(set) var card: CatalogCard?
    private(set) var prints: [EffectivePrint] = []
    private(set) var symbolTable: CatalogSymbolTable = .empty
    /// The Legality section; nil hides it: no gameplay print is released, or it could not be read.
    private(set) var legality: LegalitySection?
    /// The print the reader last tapped; nil until then.
    private(set) var shownPrintID: UUID?
    /// The owner's copies of each print, once the owned count index has answered; nil until
    /// then, and always without a collection.
    private(set) var ownedByPrint: [UUID: Int]?
    private(set) var loaded = false
    /// The card could not be read from the catalog.
    private(set) var failed = false

    /// The refresh opening the card queued, so a test can await it.
    @ObservationIgnored private(set) var refreshWork: Task<Void, Never>?
    @ObservationIgnored private let appModel: AppModel
    @ObservationIgnored private let representativePrintID: UUID?
    /// The search's representative print for this card, read when none was given. Observed: it can
    /// arrive after the screen has drawn, and change the print shown.
    private var searchRepresentativeID: UUID?
    @ObservationIgnored private let now: @Sendable () -> Date
    @ObservationIgnored private let timeZone: TimeZone
    @ObservationIgnored private var opened = false
    @ObservationIgnored private let ownedCountLookup: CatalogSearchModel.OwnedCounts?
    @ObservationIgnored private let sleep: @Sendable (Duration) async throws -> Void
    /// Raised at the start of each reread, so a read that answers after a newer one changes nothing.
    @ObservationIgnored private var readGeneration = 0
    @ObservationIgnored private var pendingReread: Task<Void, Never>?

    /// How long after the last commit the screen rereads the prints and owned counts.
    static let changeDebounce: Duration = .milliseconds(100)

    init(
        appModel: AppModel, oracleID: UUID, representativePrintID: UUID? = nil, source: CardViewed.Source,
        now: @escaping @Sendable () -> Date = { Date() }, timeZone: TimeZone = .current,
        sleep: @escaping @Sendable (Duration) async throws -> Void = { try await Task.sleep(for: $0) },
        ownedCounts: CatalogSearchModel.OwnedCounts? = nil
    ) {
        self.appModel = appModel
        self.sleep = sleep
        self.oracleID = oracleID
        self.representativePrintID = representativePrintID
        self.source = source
        self.now = now
        self.timeZone = timeZone
        if let ownedCounts {
            ownedCountLookup = ownedCounts
        } else if let collection = appModel.collection {
            ownedCountLookup = { ids in try await collection.ownedCounts(oracleIDs: ids) }
        } else {
            ownedCountLookup = nil
        }
    }

    // MARK: Opening

    /// Loads the card once, then queues its prints for refresh, records the view, and records
    /// one card_viewed. Later calls do nothing.
    func open() async {
        guard !opened else { return }
        opened = true
        await load()
        guard card != nil else { return }
        let ids = Set(prints.map(\.id))
        if let refresher = appModel.refresher, !ids.isEmpty {
            refreshWork = Task { await refresher.refresh(printIDs: ids, trigger: .view) }
        }
        if let user = appModel.userDatabase {
            try? await RecentCardViews(user: user).recordView(oracleID: oracleID)
        }
        let online = await appModel.networkStatus.isAvailable
        appModel.record(CardViewed(source: source, printCount: prints.count, online: online))
    }

    private func load() async {
        guard let catalog = appModel.catalog, let effective = appModel.effectiveCatalog else {
            failed = true
            loaded = true
            return
        }
        do {
            card = try await catalog.card(id: oracleID)
            prints = try await effective.prints(oracleID: oracleID)
            failed = card == nil
        } catch {
            failed = true
        }
        if let catalogSearch = appModel.catalogSearch {
            symbolTable = (try? await catalogSearch.symbolTable()) ?? .empty
            if representativePrintID == nil, let card {
                searchRepresentativeID = await Self.searchRepresentative(of: card, in: catalogSearch)
            }
            if let card {
                let firstRelease = try? await catalogSearch.firstGameplayRelease(
                    oracleID: oracleID, today: Self.dayText(now()))
                let dataAsOf = catalog.manifest.seed.sourceUpdatedAt
                legality = Self.legalitySection(
                    rows: CardLegality.rows(card.legalities),
                    state: CardLegality.state(firstRelease: firstRelease, catalogDataAsOf: dataAsOf),
                    catalogDataAsOf: dataAsOf)
            }
        }
        await loadOwnedCounts()
        loaded = true
    }

    /// Rereads the prints and the owned counts after a commit to the collection or the overlay.
    /// A reread that answers after a newer one has started changes nothing.
    func collectionChanged() async {
        readGeneration += 1
        let generation = readGeneration
        if let effective = appModel.effectiveCatalog, let reread = try? await effective.prints(oracleID: oracleID) {
            guard generation == readGeneration else { return }
            prints = reread
        }
        await loadOwnedCounts()
    }

    /// Calls `collectionChanged()` 100 ms after the last commit, until the view goes away.
    func observeChanges() async {
        guard let collection = appModel.collection else { return }
        for await _ in collection.changes() {
            pendingReread?.cancel()
            let sleep = sleep
            pendingReread = Task { [weak self] in
                do { try await sleep(Self.changeDebounce) } catch { return }
                await self?.collectionChanged()
            }
        }
        pendingReread?.cancel()
    }

    private func loadOwnedCounts() async {
        let generation = readGeneration
        guard let ownedCountLookup, let counts = try? await ownedCountLookup([oracleID]),
              generation == readGeneration
        else { return }
        ownedByPrint = counts[oracleID]?.byPrint ?? [:]
    }

    // MARK: Presentation

    /// Whether the screen offers Add and Add To Collection: only with a collection and a catalog.
    var canAdd: Bool {
        appModel.collection != nil && appModel.effectiveCatalog?.isCatalogAvailable == true
    }

    /// The print the top of the screen shows until another is tapped: the one given, else the
    /// search's (Decision 3: no special print, released first, newest first), else the newest
    /// released print, else the newest.
    var representativePrint: EffectivePrint? {
        for id in [representativePrintID, searchRepresentativeID].compactMap(\.self) {
            if let print = prints.first(where: { $0.id == id }) { return print }
        }
        let today = Self.dayText(now())
        return prints.first { ($0.base.releasedAt ?? "~") <= today } ?? prints.first
    }

    /// The print the top image, the artist, and the filled Add To Collection are for: the one last
    /// tapped while the card lists it, else the representative print.
    var shownPrint: EffectivePrint? {
        prints.first { $0.id == shownPrintID } ?? representativePrint
    }

    /// Shows `print` at the top of the screen. It records no usage event: the card was opened once.
    func show(_ print: EffectivePrint) {
        shownPrintID = print.id
    }

    func isShown(_ print: EffectivePrint) -> Bool { shownPrint?.id == print.id }

    /// "Showing {SET} #{number}.", what VoiceOver says after a print's row is tapped.
    static func showingAnnouncement(_ print: CatalogPrint) -> String { "Showing \(printTitle(print))." }

    /// The Legality section for `state`; nil hides it.
    static func legalitySection(rows: [LegalityRow], state: LegalityState, catalogDataAsOf: String?) -> LegalitySection? {
        let dataDate = catalogDataAsOf.flatMap(Timestamp.date(from:)).map { $0.formatted(utcDateStyle) }
        switch state {
        case .releasePending:
            return nil
        case .current:
            return .list(rows: rows, asOf: dataDate.map { "Catalog data as of \($0)." })
        case .refreshPending(let firstRelease):
            guard let dataDate, let releaseDate = releaseDateText(day: firstRelease) else { return nil }
            return .pending(
                "Legality isn't shown because the catalog data, from \(dataDate), may predate this card's release on "
                    + "\(releaseDate). An app update with newer catalog data will show it.")
        }
    }

    /// "{Format}, {Status}", as VoiceOver reads a legality row.
    static func legalityAccessibilityLabel(_ row: LegalityRow) -> String {
        "\(row.format.label), \(row.status.displayText)"
    }

    /// The faces in order, or the card itself when it has none.
    var faces: [Face] {
        guard let card else { return [] }
        guard !card.faces.isEmpty else {
            return [Face(name: card.name, manaCost: card.manaCost, typeLine: card.typeLine,
                         oracleText: Self.trimmedOracleText(card.oracleText))]
        }
        return card.faces.map {
            Face(name: $0.name, manaCost: $0.manaCost, typeLine: $0.typeLine, oracleText: Self.trimmedOracleText($0.oracleText))
        }
    }

    /// The representative print the catalog search gives `card`, found by searching its exact
    /// name, which ranks first; nil when the search does not list the card (a card with only
    /// special prints, or a name shorter than a search).
    static func searchRepresentative(of card: CatalogCard, in search: CatalogSearch) async -> UUID? {
        let page = try? await search.search(text: card.name, filters: CatalogSearchFilters())
        return page?.rows.first { $0.oracleID == card.id }?.representativePrintID
    }

    /// "Owned: {n}" or "Not Owned"; nil until the count is known, and always without a collection.
    func ownedText(for printID: UUID) -> String? {
        ownedByPrint.map { CatalogSearchModel.ownedText($0[printID] ?? 0) }
    }

    /// "Prices as of {date}.", the oldest price date among the prints shown.
    var priceDateText: String? {
        oldestPriceDate.map { "Prices as of \($0.formatted(dateStyle))." }
    }

    /// "Prices may be out of date." when the oldest price date is more than 7 days before now.
    var priceWarning: String? {
        guard let oldest = oldestPriceDate, now().timeIntervalSince(oldest) > Self.priceAgeLimit else { return nil }
        return Self.outOfDate
    }

    private var oldestPriceDate: Date? { prints.map(\.pricesAsOf).min() }

    /// The release date in the medium style of en-US (`Jul 16, 2010`); nil without one.
    func releaseDateText(_ print: CatalogPrint) -> String? {
        print.releasedAt.flatMap(Self.releaseDateText(day:))
    }

    /// A `YYYY-MM-DD` day in the medium style of en-US; nil when it names no day.
    private static func releaseDateText(day: String) -> String? {
        (try? Date("\(day)T00:00:00Z", strategy: .iso8601))?.formatted(utcDateStyle)
    }

    private static var utcDateStyle: Date.FormatStyle { dateStyle(timeZone: TimeZone(identifier: "UTC")!) }

    private var dateStyle: Date.FormatStyle { Self.dateStyle(timeZone: timeZone) }

    static func dateStyle(timeZone: TimeZone) -> Date.FormatStyle {
        let locale = Locale(identifier: "en_US")
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = timeZone
        calendar.locale = locale
        return Date.FormatStyle(date: .abbreviated, time: .omitted, locale: locale, calendar: calendar, timeZone: timeZone)
    }

    /// `YYYY-MM-DD` in UTC, as the catalog stores release dates.
    static func dayText(_ date: Date) -> String {
        date.formatted(.iso8601.year().month().day().dateSeparator(.dash))
    }

    /// The prices of the print's USD group when any USD price exists, else of its EUR group,
    /// labelled by finish; empty for "No Price".
    static func priceLines(_ print: EffectivePrint) -> [PriceLine] {
        let prices = print.prices
        let usd: [(String, Decimal?)] = [("Nonfoil", prices.usd), ("Foil", prices.usdFoil), ("Etched", prices.usdEtched)]
        let eur: [(String, Decimal?)] = [("Nonfoil", prices.eur), ("Foil", prices.eurFoil)]
        let lines: (String, [(String, Decimal?)]) -> [PriceLine] = { symbol, group in
            group.compactMap { label, value in value.map { PriceLine(label: label, value: money($0, symbol: symbol)) } }
        }
        let dollars = lines("$", usd)
        return dollars.isEmpty ? lines("€", eur) : dollars
    }

    /// `value` rounded half up to cents with comma grouping, after `symbol`: `$1,234.57`, `€0.90`.
    static func money(_ value: Decimal, symbol: String) -> String {
        let usd = USDFormat.string(value)
        guard symbol != "$", let dollar = usd.firstIndex(of: "$") else { return usd }
        return usd.replacingCharacters(in: dollar...dollar, with: symbol)
    }

    /// "Scryfall no longer lists this printing." for a print the last refresh did not find.
    static func missingNote(_ print: EffectivePrint) -> String? {
        if case .missingOnScryfall = print.refreshState { return notListed }
        return nil
    }

    /// `{SET} #{number}`.
    static func printTitle(_ print: CatalogPrint) -> String {
        print.title
    }

    /// `{name} ({SET} #{number})`, as the add and Undo notices name a print.
    static func printLabel(_ print: CatalogPrint) -> String {
        "\(print.name) (\(printTitle(print)))"
    }

    /// "Added {count} {name} ({SET} #{number}). You now own {n}."
    static func addedMessage(count: Int, print: CatalogPrint, owned: Int) -> String {
        "Added \(count.formatted(.number.locale(Locale(identifier: "en_US")))) \(printLabel(print)). "
            + "You now own \(owned.formatted(.number.locale(Locale(identifier: "en_US"))))."
    }

    /// "Couldn't add {name} ({SET} #{number}). Try again.", for an add refused or failed.
    static func addFailedMessage(_ print: CatalogPrint) -> String {
        "Couldn't add \(printLabel(print)). Try again."
    }

    /// Oracle text without its leading and trailing blank lines; interior blank lines stay.
    static func trimmedOracleText(_ text: String?) -> String? {
        guard let text else { return nil }
        var lines = text.split(separator: "\n", omittingEmptySubsequences: false)
        while let first = lines.first, first.allSatisfy(\.isWhitespace) { lines.removeFirst() }
        while let last = lines.last, last.allSatisfy(\.isWhitespace) { lines.removeLast() }
        return lines.isEmpty ? nil : lines.joined(separator: "\n")
    }

    // MARK: Add To Collection

    /// Adds `count` copies of `print` from the full form and raises a toast without Undo (the
    /// form offers none, as the web's). A refused or failed add raises "Couldn't add …" instead.
    /// Answers whether the copies were saved. Quick Add's Full Form adds with source
    /// `quick_add`; card detail, wherever it was opened from, with source `search`.
    func addToCollection(print: EffectivePrint, finish: Finish, condition: Condition, notes: String, count: Int) async -> Bool {
        guard let collection = appModel.collection else { return false }
        let fromQuickAdd = source == .quickAdd
        let trimmed = notes.trimmingCharacters(in: .whitespacesAndNewlines)
        let request = AddCopiesRequest(
            identity: .print(print.id), finish: .exactly(finish), condition: condition,
            notes: trimmed.isEmpty ? nil : trimmed, count: count, source: fromQuickAdd ? .quickAdd : .search)
        guard let result = try? await collection.add(request) else {
            appModel.toasts.show(Self.addFailedMessage(print.base), key: Self.addToCollectionToastKey)
            return false
        }
        appModel.record(CopyAdded(source: fromQuickAdd ? .quickAdd : .search, count: count, result: result, condition: condition))
        appModel.toasts.show(
            Self.addedMessage(count: count, print: print.base, owned: result.printCopyCount ?? count),
            key: Self.addToCollectionToastKey)
        await loadOwnedCounts()
        return true
    }
}
