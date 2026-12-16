// The Collection tab's model (change add-ios-catalog-and-collection, Decisions 11, 12, 18, and
// 19, and Global Constraints, "Limits" and "App Strings"): the snapshot of the collection under
// the search, sort, and filters, with tiles and a value caption that always describe the whole
// collection. The search settles 300 ms after the last keystroke; a commit to the copies or
// the overlay rebuilds the snapshot 100 ms after the last one. Each sort or filter change and
// each settled search records one collection_view_changed; the first load, a reload, and a
// rebuild after a commit record nothing.
import Foundation
import GrimoireCollection
import GrimoireData
import GrimoireEvents
import Observation

@MainActor @Observable
final class CollectionModel {
    enum Phase: Equatable {
        case loading
        case ready
        /// The snapshot could not be read; `errorDetails` says why.
        case failed
    }

    /// The groups for a query, with the whole collection's totals.
    typealias Snapshot = @Sendable (CollectionQuery) async throws -> CollectionSnapshot

    static let searchDebounce: Duration = .milliseconds(300)
    static let changeDebounce: Duration = .milliseconds(100)
    static let maxLength = 200

    static let title = "Collection"
    static let prompt = "Search Your Collection"
    static let loadingText = "Loading your collection"
    static let noMatchTitle = "No Matching Cards"
    static let errorTitle = "Couldn't Open Your Collection"

    /// The search as typed, cut at 200 code points.
    private(set) var text = ""
    private(set) var sort: CollectionSort = .name
    private(set) var finishFilter: Finish?
    private(set) var conditionFilter: Condition?
    private(set) var priceFilter: PriceFilter = .all
    private(set) var phase: Phase = .loading
    private(set) var snapshot: CollectionSnapshot?
    private(set) var errorDetails: String?
    /// Whether any group has the `unknown` finish, so the filter sheet offers it.
    private(set) var hasUnknownFinish = false

    /// The trimmed search the snapshot shown answers.
    @ObservationIgnored private var settledText = ""
    @ObservationIgnored private let appModel: AppModel
    @ObservationIgnored private let sleep: @Sendable (Duration) async throws -> Void
    @ObservationIgnored private let timeZone: TimeZone
    @ObservationIgnored private let read: Snapshot?
    @ObservationIgnored private var pendingSearch: Task<Void, Never>?
    @ObservationIgnored private var pendingRebuild: Task<Void, Never>?
    /// Raised on each read, so an answer for an earlier query is dropped.
    @ObservationIgnored private var generation = 0

    /// `snapshot` replaces the collection's snapshot, for tests.
    init(
        appModel: AppModel,
        sleep: @escaping @Sendable (Duration) async throws -> Void = { try await Task.sleep(for: $0) },
        timeZone: TimeZone = .current, snapshot: Snapshot? = nil
    ) {
        self.appModel = appModel
        self.sleep = sleep
        self.timeZone = timeZone
        if let snapshot {
            read = snapshot
        } else if let collection = appModel.collection {
            read = { query in try await collection.snapshot(query) }
        } else {
            read = nil
        }
    }

    // MARK: Reading

    private var query: CollectionQuery {
        CollectionQuery(
            text: settledText, sort: sort, finishes: Set(finishFilter.map { [$0] } ?? []),
            conditions: Set(conditionFilter.map { [$0] } ?? []), price: priceFilter)
    }

    /// Reads the snapshot for the current query without recording anything: the first load,
    /// Try Again, and each return to the tab.
    func load() async {
        _ = await reload()
    }

    /// Try Again, after the snapshot could not be read.
    func tryAgain() async {
        await load()
    }

    /// Reads the snapshot for the current query and shows it unless a later read has started.
    /// Answers the query and its snapshot, shown or not; nil when the read failed.
    private func reload() async -> (query: CollectionQuery, snapshot: CollectionSnapshot)? {
        guard let read else { return nil }
        generation += 1
        let generation = generation
        let query = query
        do {
            let answer = try await read(query)
            if generation == self.generation {
                snapshot = answer
                errorDetails = nil
                phase = .ready
            }
            // An answer with no search or filter holds every group, so it settles the
            // filter sheet's Unknown; a narrower one can only show that some group has it.
            let unknown = answer.groups.contains { $0.finish == .unknown }
            if query.text.isEmpty, query.finishes.isEmpty, query.conditions.isEmpty, query.price == .all {
                hasUnknownFinish = unknown
            } else if unknown {
                hasUnknownFinish = true
            }
            return (query, answer)
        } catch {
            if generation == self.generation {
                errorDetails = String(describing: error)
                phase = .failed
            }
            return nil
        }
    }

    /// Reads the snapshot, then records one collection_view_changed from this change's own
    /// query and answer, even when a later change's answer is the one shown.
    private func reloadAndRecord() async {
        guard let (query, answer) = await reload() else { return }
        let sort: CollectionViewChanged.Sort = switch query.sort {
        case .name: .name
        case .value: .value
        case .recent: .recent
        }
        let filterCount = query.finishes.count + query.conditions.count + (query.price == .all ? 0 : 1)
        appModel.record(CollectionViewChanged(
            sort: sort, filterCount: filterCount, searching: !query.text.isEmpty, groupCount: answer.groups.count))
    }

    /// Rebuilds the snapshot 100 ms after the last commit to the copies or the overlay, until
    /// the view goes away. Records nothing.
    func observeChanges() async {
        guard let collection = appModel.collection else { return }
        for await _ in collection.changes() {
            pendingRebuild?.cancel()
            let sleep = sleep
            pendingRebuild = Task { [weak self] in
                do { try await sleep(Self.changeDebounce) } catch { return }
                await self?.load()
            }
        }
        pendingRebuild?.cancel()
    }

    // MARK: Search, sort, and filters

    /// The search as typed, without leading White_Space and cut at 200 code points, so leading
    /// space never pushes a letter past the cap; it settles 300 ms after the last change.
    /// Trailing space stays until `CollectionQuery` trims it.
    func updateText(_ newValue: String) {
        var scalars = String.UnicodeScalarView()
        scalars.append(contentsOf: newValue.unicodeScalars.drop { $0.properties.isWhitespace }.prefix(Self.maxLength))
        text = String(scalars)
        pendingSearch?.cancel()
        let sleep = sleep
        pendingSearch = Task { [weak self] in
            do { try await sleep(Self.searchDebounce) } catch { return }
            await self?.settleSearch()
        }
    }

    /// Clear Search: empties the search and shows every group at once.
    func clearSearch() {
        pendingSearch?.cancel()
        text = ""
        pendingSearch = Task { [weak self] in await self?.settleSearch() }
    }

    private func settleSearch() async {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed != settledText else { return }
        settledText = trimmed
        await reloadAndRecord()
    }

    func setSort(_ newValue: CollectionSort) async {
        guard newValue != sort else { return }
        sort = newValue
        await reloadAndRecord()
    }

    func setFinishFilter(_ newValue: Finish?) async {
        guard newValue != finishFilter else { return }
        finishFilter = newValue
        await reloadAndRecord()
    }

    func setConditionFilter(_ newValue: Condition?) async {
        guard newValue != conditionFilter else { return }
        conditionFilter = newValue
        await reloadAndRecord()
    }

    func setPriceFilter(_ newValue: PriceFilter) async {
        guard newValue != priceFilter else { return }
        priceFilter = newValue
        await reloadAndRecord()
    }

    /// Applies the filter sheet's three choices as one change.
    func setFilters(finish: Finish?, condition: Condition?, price: PriceFilter) async {
        guard finish != finishFilter || condition != conditionFilter || price != priceFilter else { return }
        finishFilter = finish
        conditionFilter = condition
        priceFilter = price
        await reloadAndRecord()
    }

    func clearFilters() async {
        await setFilters(finish: nil, condition: nil, price: .all)
    }

    /// The active filters, one per chip.
    var filterCount: Int {
        (finishFilter == nil ? 0 : 1) + (conditionFilter == nil ? 0 : 1) + (priceFilter == .all ? 0 : 1)
    }

    // MARK: Presentation

    var groups: [CollectionGroup] { snapshot?.groups ?? [] }

    /// No copies at all: the empty state, whatever the search or filters.
    var isEmpty: Bool { snapshot?.totals.groups == 0 }

    var valueText: String { USDFormat.string(snapshot?.totals.valueUSD ?? 0) }
    var copiesText: String { countText(snapshot?.totals.copies ?? 0) }
    var uniqueCardsText: String { countText(snapshot?.totals.groups ?? 0) }

    /// "{n} groups have no price. Prices as of {date}.", without the first sentence when every
    /// group is priced, or "No group has a price yet." (Decision 12).
    var valueCaption: String? {
        guard let totals = snapshot?.totals, totals.groups > 0 else { return nil }
        guard totals.priced > 0, let date = totals.oldestPriceDate else { return "No group has a price yet." }
        let unpriced = totals.missingPrice + totals.missingFinish
        let dated = "Prices as of \(date.formatted(CardDetailModel.dateStyle(timeZone: timeZone)))."
        switch unpriced {
        case 0: return dated
        case 1: return "1 group has no price. \(dated)"
        default: return "\(countText(unpriced)) groups have no price. \(dated)"
        }
    }

    /// "{n} of {total} groups match “{q}”." while a search is shown.
    var searchStatus: String? {
        guard !settledText.isEmpty, let snapshot else { return nil }
        return "\(countText(snapshot.matchingGroupCount)) of \(countText(snapshot.totals.groups)) groups match “\(settledText)”."
    }

    /// "No groups match “{q}”." when a search matches nothing; nil when only filters do.
    var noMatchSentence: String? {
        settledText.isEmpty ? nil : "No groups match “\(settledText)”."
    }

    /// The group's print line: `{SET} #{number} · {Finish} · {Condition}`, without the print
    /// when it has no set code.
    static func detailLine(_ group: CollectionGroup) -> String {
        ([printText(group)].compactMap(\.self) + [group.finish.label, group.condition.label]).joined(separator: " · ")
    }

    /// The group's stored `{SET} #{number}`; nil without a set code.
    static func printText(_ group: CollectionGroup) -> String? {
        guard let setCode = group.setCode else { return nil }
        return group.collectorNumber.map { "\(TextCase.upper(setCode)) #\($0)" } ?? TextCase.upper(setCode)
    }

    /// `{name} ({SET} #{number})`, or the name alone without a set code.
    static func groupLabel(_ group: CollectionGroup) -> String {
        printText(group).map { "\(group.name) (\($0))" } ?? group.name
    }

    /// The row's `×{n}` as VoiceOver reads it: "1 copy" or "{n} copies".
    static func copiesLabel(_ count: Int) -> String {
        count == 1 ? "1 copy" : "\(countText(count)) copies"
    }

    /// The estimate, or "No Price".
    static func valueText(_ group: CollectionGroup) -> String {
        group.valuation.estimatedValueUSD.map(USDFormat.string) ?? CardDetailModel.noPrice
    }

    /// "Print Not In This Catalog" or "No Printing" for an MTG group the catalog cannot price.
    static func printStateText(_ group: CollectionGroup) -> String? {
        switch group.printState {
        case .notInCatalog: "Print Not In This Catalog"
        case .noPrint: "No Printing"
        default: nil
        }
    }

    static func sortLabel(_ sort: CollectionSort) -> String {
        switch sort {
        case .name: "Name"
        case .value: "Highest Value"
        case .recent: "Recently Added"
        }
    }

    static func priceLabel(_ price: PriceFilter) -> String {
        switch price {
        case .all: "All"
        case .priced: "Priced"
        case .noPrice: "No Price"
        }
    }
}
