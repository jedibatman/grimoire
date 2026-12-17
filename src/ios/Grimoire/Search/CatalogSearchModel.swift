// The Search tab's model (change add-ios-catalog-and-collection, Decisions 3, 4, 15, 18, and
// 19). Text is capped at 200 code points; a search starts 300 ms after the last change to the
// text or the filters, from 2 code points of trimmed text, or with no text and at least one
// filter. Each settled result records one catalog_search, which holds the text's length and
// never the text; a result for earlier text is dropped. With no search the screen shows the
// recently viewed cards. Owned counts show nothing until the owned count index answers.
import Foundation
import GrimoireCollection
import GrimoireData
import GrimoireEvents
import Observation

/// One card in the Search tab's list: a search result or a recently viewed card.
struct CardRow: Equatable, Identifiable, Hashable {
    var id: UUID { oracleID }
    let oracleID: UUID
    let name: String
    let manaCost: String?
    let typeLine: String?
    let printCount: Int
    /// The print the filled Add To Collection adds; nil for a recently viewed card, whose
    /// detail picks it.
    let representativePrintID: UUID?

    /// "{n} Prints", or "1 Print".
    var printCountText: String {
        "\(printCount.formatted(.number.locale(Locale(identifier: "en_US")))) \(printCount == 1 ? "Print" : "Prints")"
    }
}

extension CardRow {
    init(_ row: CatalogSearchRow) {
        self.init(
            oracleID: row.oracleID, name: row.name, manaCost: row.manaCost, typeLine: row.typeLine,
            printCount: row.printCount, representativePrintID: row.representativePrintID)
    }

    init(_ card: CatalogCard) {
        self.init(
            oracleID: card.id, name: card.name, manaCost: card.manaCost, typeLine: card.typeLine,
            printCount: card.printCount, representativePrintID: nil)
    }
}

@MainActor @Observable
final class CatalogSearchModel {
    enum Phase: Equatable {
        /// No search: the recently viewed cards, or the sentence that stands in for them.
        case idle
        /// A search has settled and its first page has not answered yet.
        case searching
        case results
        case noResults
        /// The catalog could not be opened, or a search could not read it.
        case catalogUnavailable
    }

    /// A page of results for the text, the filters, and the offset.
    typealias Search = @Sendable (String, CatalogSearchFilters, Int) async throws -> CatalogSearchPage
    /// The owner's copies of each Oracle card.
    typealias OwnedCounts = @Sendable ([UUID]) async throws -> [UUID: OwnedCount]

    static let debounce: Duration = .milliseconds(300)
    static let maxLength = 200
    static let minLength = 2
    static let idleSentence = "Every Magic card, offline."
    static let noResultsTitle = "No Cards Found"

    /// The no-results sentence; a search with no text, by filters only, says the filters match nothing.
    static func noResultsSentence(_ text: String) -> String {
        text.isEmpty ? "No cards match these filters." : "Nothing matches “\(text)”. Check the spelling or clear the filters."
    }

    private(set) var text = ""
    private(set) var filters = CatalogSearchFilters()
    private(set) var phase: Phase
    private(set) var rows: [CardRow] = []
    private(set) var hasMore = false
    private(set) var recent: [CardRow] = []
    /// The catalog's symbols, for mana costs and the colour filters.
    private(set) var symbolTable: CatalogSymbolTable = .empty
    private(set) var setOptions: [CatalogSet] = []
    private(set) var rarityOptions: [String] = []
    private(set) var typeOptions: [String] = []
    /// The owner's copies of each card shown, once the owned count index has answered.
    private(set) var ownedCounts: [UUID: Int] = [:]
    /// The trimmed text of the results shown, for the no-results sentence.
    private(set) var shownText = ""

    @ObservationIgnored private let appModel: AppModel
    @ObservationIgnored private let sleep: @Sendable (Duration) async throws -> Void
    @ObservationIgnored private let search: Search?
    @ObservationIgnored private let ownedCountLookup: OwnedCounts?
    /// The latest settle-and-search; replaced on each change.
    @ObservationIgnored private var pending: Task<Void, Never>?
    /// Raised on each change, so an answer for earlier text or filters is dropped.
    @ObservationIgnored private var generation = 0
    /// The query whose results are shown; nil when idle or before the first answer.
    @ObservationIgnored private var shownQuery: Query?
    /// The query of the search running now, whose answer is still wanted.
    @ObservationIgnored private var runningQuery: Query?
    @ObservationIgnored private var loadingMore = false

    private struct Query: Equatable {
        let text: String
        let filters: CatalogSearchFilters
    }

    /// `search` and `ownedCounts` replace the catalog search and the owned count lookup, for tests.
    init(
        appModel: AppModel,
        sleep: @escaping @Sendable (Duration) async throws -> Void = { try await Task.sleep(for: $0) },
        search: Search? = nil, ownedCounts: OwnedCounts? = nil
    ) {
        self.appModel = appModel
        self.sleep = sleep
        if let search {
            self.search = search
        } else if let catalogSearch = appModel.catalogSearch {
            self.search = { text, filters, offset in try await catalogSearch.search(text: text, filters: filters, offset: offset) }
        } else {
            self.search = nil
        }
        if let ownedCounts {
            ownedCountLookup = ownedCounts
        } else if let collection = appModel.collection {
            ownedCountLookup = { ids in try await collection.ownedCounts(oracleIDs: ids) }
        } else {
            ownedCountLookup = nil
        }
        phase = appModel.catalogSearch == nil ? .catalogUnavailable : .idle
    }

    /// The text as typed, cut at 200 code points; a change settles before it searches.
    func updateText(_ newValue: String) {
        var scalars = String.UnicodeScalarView()
        scalars.append(contentsOf: newValue.unicodeScalars.prefix(Self.maxLength))
        text = String(scalars)
        schedule()
    }

    func updateFilters(_ newValue: CatalogSearchFilters) {
        filters = newValue
        schedule()
    }

    /// "Owned: {n}" or "Not Owned"; nil until the count is known, and always without a collection.
    func ownedText(for oracleID: UUID) -> String? {
        ownedCounts[oracleID].map(Self.ownedText)
    }

    static func ownedText(_ count: Int) -> String {
        count > 0 ? "Owned: \(count.formatted(.number.locale(Locale(identifier: "en_US"))))" : "Not Owned"
    }

    /// The query the text and filters make: text shorter than 2 code points counts as none,
    /// and nil means idle.
    private var query: Query? {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        let searchText = trimmed.unicodeScalars.count >= Self.minLength ? trimmed : ""
        guard !searchText.isEmpty || filters.count > 0 else { return nil }
        return Query(text: searchText, filters: filters)
    }

    private func schedule() {
        guard let search else { return }
        let query = query
        // The search running now is for this very query (a trailing space, a retyped letter):
        // its answer is still wanted, so its task goes on, and nothing new is searched.
        if let query, query == runningQuery { return }
        // Any other change cancels the pending or running search and drops its answer.
        pending?.cancel()
        pending = nil
        generation += 1
        runningQuery = nil
        guard let query else {
            shownQuery = nil
            rows = []
            hasMore = false
            phase = .idle
            return
        }
        // The results shown already answer this query.
        guard query != shownQuery else { return }
        let generation = generation
        let sleep = sleep
        pending = Task { [weak self] in
            do { try await sleep(Self.debounce) } catch { return }
            await self?.run(query, search: search, generation: generation)
        }
    }

    private func run(_ query: Query, search: Search, generation: Int) async {
        guard generation == self.generation else { return }
        runningQuery = query
        if phase == .idle { phase = .searching }
        let clock = ContinuousClock()
        let start = clock.now
        let page: CatalogSearchPage
        do {
            page = try await search(query.text, query.filters, 0)
        } catch {
            guard generation == self.generation else { return }
            runningQuery = nil
            shownQuery = nil
            rows = []
            hasMore = false
            phase = .catalogUnavailable
            return
        }
        guard generation == self.generation else { return }
        runningQuery = nil
        shownQuery = query
        let elapsed = start.duration(to: clock.now)
        rows = page.rows.map(CardRow.init)
        hasMore = page.hasMore
        shownText = query.text
        phase = rows.isEmpty ? .noResults : .results
        appModel.record(CatalogSearched(
            surface: .search, resultCount: page.rows.count, queryLength: query.text.unicodeScalars.count,
            filterCount: query.filters.count, substringMatches: page.substringOnlyCount,
            durationMs: Int((elapsed / .milliseconds(1)).rounded())))
        await loadOwnedCounts(rows.map(\.oracleID))
    }

    /// The next page, when the last row shown appears.
    func loadMore() async {
        guard hasMore, !loadingMore, let query = shownQuery, let search else { return }
        loadingMore = true
        defer { loadingMore = false }
        let generation = generation
        guard let page = try? await search(query.text, query.filters, rows.count), generation == self.generation else { return }
        let added = page.rows.map(CardRow.init)
        rows += added
        hasMore = page.hasMore
        await loadOwnedCounts(added.map(\.oracleID))
    }

    /// Loads the recently viewed cards, the symbol table, and the owned counts of every card
    /// shown. The view calls it each time the tab's list appears.
    func appear() async {
        guard let catalog = appModel.catalog else { return }
        if symbolTable == .empty, let catalogSearch = appModel.catalogSearch {
            symbolTable = (try? await catalogSearch.symbolTable()) ?? .empty
        }
        await loadRecent(catalog)
        await loadOwnedCounts(rows.map(\.oracleID) + recent.map(\.oracleID))
    }

    private func loadRecent(_ catalog: CatalogStore) async {
        guard let user = appModel.userDatabase,
              let ids = try? await RecentCardViews(user: user).recent()
        else { return }
        var cards: [CardRow] = []
        for id in ids {
            if let card = try? await catalog.card(id: id) { cards.append(CardRow(card)) }
        }
        recent = cards
    }

    /// Reloads the owned counts of every card shown; the view calls it after each collection change.
    func collectionChanged() async {
        await loadOwnedCounts(rows.map(\.oracleID) + recent.map(\.oracleID))
    }

    private func loadOwnedCounts(_ ids: [UUID]) async {
        guard let ownedCountLookup, !ids.isEmpty, let counts = try? await ownedCountLookup(ids) else { return }
        for (id, count) in counts { ownedCounts[id] = count.copies }
    }

    /// The set, rarity, and card type options, read once for the filter sheet.
    func loadFilterOptions() async {
        guard setOptions.isEmpty, let catalogSearch = appModel.catalogSearch else { return }
        setOptions = (try? await catalogSearch.setOptions()) ?? []
        rarityOptions = (try? await catalogSearch.rarityOptions()) ?? []
        typeOptions = (try? await catalogSearch.typeOptions()) ?? []
    }
}
