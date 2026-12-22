// Quick Add (change add-ios-catalog-and-collection, Decisions 3, 14, 16, and 18, and the spec's
// "Phone Quick Add"), as the web's Quick Add page: Finish, Condition, and Set settings kept in
// UserDefaults until changed; a Card Name field that, from 2 code points and 250 ms after the
// last keystroke, offers up to 8 cards in the set, each with a print, its print count, and the
// owner's copies; a text like `m10 146` also offers that print. Return or Add adds one copy
// of the active option's print with the settings, after every add pressed before it, and asks
// the field to select its text. Return while the current text's results are pending starts
// that search at once, waits for it, and adds its first option only if the text is still the
// current one, so an add never comes from earlier text. Each add goes at the top of Added This
// Visit with Undo; a successful add raises no toast, and a refusal shows in the status line.
// A failed search says so there too, and Return, or the next settle of the same text, asks
// again, as the web does; a search that answers with no options says "No cards match “{q}”.".
// While the sheet is shown, the options' owned counts follow each commit to the collection.
import Foundation
import GrimoireCollection
import GrimoireData
import GrimoireEvents
import Observation

@MainActor @Observable
final class QuickAddModel {
    struct Settings: Equatable {
        var foil = false
        var condition: Condition = .nearMint
        /// Nil: Any Set.
        var setCode: String?
    }

    /// One card offered, with the print an add takes.
    struct Option: Identifiable, Equatable {
        var id: UUID { print.id }
        let oracleID: UUID
        let printCount: Int
        let print: EffectivePrint

        /// `{name} · {SET} #{number}`.
        var title: String { "\(print.base.name) · \(print.base.title)" }

        /// "({n} prints)" when the card has more than one.
        var printCountText: String? { printCount > 1 ? "(\(countText(printCount)) prints)" : nil }
    }

    /// The active card's prints in the set, while Other Prints lists them.
    struct OtherPrints: Equatable {
        let option: Option
        let prints: [EffectivePrint]
    }

    struct LogRow: Identifiable, Equatable {
        enum State: Equatable { case added, undoing, removed, changed, missing }

        let id: Int
        let print: CatalogPrint
        let finish: Finish
        let condition: Condition
        let owned: Int
        let copyIDs: [UUID]
        var state: State

        /// `{name} · {SET} #{number} · {Finish} · {Condition}`.
        var title: String {
            "\(print.name) · \(print.title) · \(finish.label) · \(condition.label)"
        }

        var ownedText: String { "Now \(countText(owned)) owned" }

        var canUndo: Bool { state == .added }

        /// "Removed", "Kept: changed since it was added", or "Already removed" after Undo.
        var resultText: String? {
            switch state {
            case .added, .undoing: nil
            case .removed: "Removed"
            case .changed: "Kept: changed since it was added"
            case .missing: "Already removed"
            }
        }
    }

    /// A name search for the text, the set filter, and at most this many cards.
    typealias NameSearch = @Sendable (String, CatalogSearchFilters, Int) async throws -> CatalogSearchPage

    static let debounce: Duration = .milliseconds(250)
    static let minLength = 2
    static let maxLength = 200
    static let maxOptions = 8
    /// The set-and-number form: a set code, one space, and a collector number (Decision 3).
    static let setAndNumberPattern = /^[A-Za-z0-9]{2,6} [0-9A-Za-z★-]+$/

    /// The screen's title, and the label of its main action and of the Collection toolbar's plus
    /// button that opens it (change shorten-ios-add-labels, Decision 1).
    static let title = "Add Cards"
    static let addLabel = "Add"
    static let fieldLabel = "Card Name"
    static let logHeading = "Added This Visit"

    private enum DefaultsKey {
        static let finish = "quickAdd.finish"
        static let condition = "quickAdd.condition"
        static let setCode = "quickAdd.set"
    }

    /// The search one text and set make.
    private struct Key: Equatable, Hashable {
        let text: String
        let setCode: String?
    }

    private struct Results {
        let options: [Option]
        let substringMatches: Int
        let durationMs: Int
    }

    private enum Pressed {
        case option(Option)
        case search(Key, Task<Results?, Never>)
    }

    private(set) var text = ""
    private(set) var settings: Settings
    /// The options for the text shown, in the search's order; empty while a new text settles.
    private(set) var options: [Option] = []
    private(set) var activeIndex = 0
    private(set) var otherPrints: OtherPrints?
    /// The owner's copies of each card offered, once the owned count index has answered.
    private(set) var ownedCounts: [UUID: Int] = [:]
    /// The status line: a refusal or a failure, cleared by the next add or Undo.
    private(set) var message: String?
    /// The current text's search failed; Return searches again.
    private(set) var searchFailed = false

    /// The web's sentence for a failed card search, naming the phone's Return key.
    static let searchFailedText = "The card search failed. Press Return to try again."

    /// The status line: the last add's or Undo's refusal or failure, else a failed search.
    var statusText: String? {
        if let message { return message }
        if searchFailed { return Self.searchFailedText }
        guard let shownKey, shownKey == currentKey, options.isEmpty else { return nil }
        return Self.noMatchText(shownKey.text)
    }

    /// The web's sentence when the current text's search answered with no options.
    static func noMatchText(_ text: String) -> String { "No cards match “\(text)”." }
    private(set) var log: [LogRow] = []
    /// Raised after each add whose text is still the field's, so the view selects that text.
    private(set) var selectionRequests = 0
    private(set) var setOptions: [CatalogSet] = []

    @ObservationIgnored private let appModel: AppModel
    @ObservationIgnored private let defaults: UserDefaults
    @ObservationIgnored private let sleep: @Sendable (Duration) async throws -> Void
    @ObservationIgnored private var countsGeneration = 0
    @ObservationIgnored private let nameSearch: NameSearch?
    @ObservationIgnored private let ownedCountLookup: CatalogSearchModel.OwnedCounts?
    @ObservationIgnored private var shownKey: Key?
    @ObservationIgnored private var lastKey: Key?
    @ObservationIgnored private var pendingSettle: Task<Void, Never>?
    /// The search for each key asked since the text last changed; a pressed Return shares it.
    @ObservationIgnored private var searches: [Key: Task<Results?, Never>] = [:]
    /// The last add queued; each add waits for the one pressed before it.
    @ObservationIgnored private var addQueue: Task<Void, Never>?
    @ObservationIgnored private var nextRowID = 0

    /// `search` and `ownedCounts` replace the catalog's name search and the owned count
    /// lookup, for tests.
    init(
        appModel: AppModel, defaults: UserDefaults = .standard,
        sleep: @escaping @Sendable (Duration) async throws -> Void = { try await Task.sleep(for: $0) },
        search: NameSearch? = nil, ownedCounts: CatalogSearchModel.OwnedCounts? = nil
    ) {
        self.appModel = appModel
        self.defaults = defaults
        self.sleep = sleep
        if let search {
            nameSearch = search
        } else if let catalogSearch = appModel.catalogSearch {
            nameSearch = { text, filters, limit in try await catalogSearch.search(text: text, filters: filters, limit: limit) }
        } else {
            nameSearch = nil
        }
        if let ownedCounts {
            ownedCountLookup = ownedCounts
        } else if let collection = appModel.collection {
            ownedCountLookup = { ids in try await collection.ownedCounts(oracleIDs: ids) }
        } else {
            ownedCountLookup = nil
        }
        settings = Settings(
            foil: defaults.string(forKey: DefaultsKey.finish) == "foil",
            condition: defaults.string(forKey: DefaultsKey.condition).flatMap(Condition.init(rawValue:)) ?? .nearMint,
            setCode: defaults.string(forKey: DefaultsKey.setCode))
    }

    // MARK: Settings

    func setFoil(_ foil: Bool) {
        settings.foil = foil
        defaults.set(foil ? "foil" : "default", forKey: DefaultsKey.finish)
    }

    func setCondition(_ condition: Condition) {
        settings.condition = condition
        defaults.set(condition.rawValue, forKey: DefaultsKey.condition)
    }

    /// The Set setting; a new set searches the text again.
    func setSetCode(_ setCode: String?) {
        settings.setCode = setCode
        if let setCode {
            defaults.set(setCode, forKey: DefaultsKey.setCode)
        } else {
            defaults.removeObject(forKey: DefaultsKey.setCode)
        }
        keyChanged()
    }

    /// The sets the Set setting offers; a stored set the catalog does not hold becomes Any Set.
    func loadSetOptions() async {
        guard setOptions.isEmpty, let catalogSearch = appModel.catalogSearch,
              let sets = try? await catalogSearch.setOptions()
        else { return }
        setOptions = sets
        if let setCode = settings.setCode, !sets.contains(where: { $0.code == setCode }) {
            setSetCode(nil)
        }
    }

    // MARK: Searching

    /// The trimmed text of the options shown.
    var shownText: String? { shownKey?.text }

    private var currentKey: Key? {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.unicodeScalars.count >= Self.minLength else { return nil }
        return Key(text: trimmed, setCode: settings.setCode)
    }

    /// The text as typed, cut at 200 code points; a new search settles 250 ms after it.
    func updateText(_ newValue: String) {
        var scalars = String.UnicodeScalarView()
        scalars.append(contentsOf: newValue.unicodeScalars.prefix(Self.maxLength))
        text = String(scalars)
        keyChanged()
    }

    /// A new text or set drops the earlier options at once, so nothing from earlier text is
    /// ever offered, and settles the new search.
    private func keyChanged() {
        let key = currentKey
        guard key != lastKey else { return }
        lastKey = key
        pendingSettle?.cancel()
        pendingSettle = nil
        searches = [:]
        options = []
        shownKey = nil
        searchFailed = false
        activeIndex = 0
        otherPrints = nil
        guard let key else { return }
        let sleep = sleep
        pendingSettle = Task { [weak self] in
            do { try await sleep(Self.debounce) } catch { return }
            await self?.load(key)
        }
    }

    /// The search for `key`, started once until it fails (`load` drops a failed one).
    private func search(_ key: Key) -> Task<Results?, Never> {
        if let running = searches[key] { return running }
        let task = Task { await self.perform(key) }
        searches[key] = task
        return task
    }

    /// Shows the results for `key` when it is still the current search, and records its
    /// catalog_search once. A failed search shows no options and says so; the next answer for
    /// the same text replaces it.
    private func load(_ key: Key) async {
        let task = search(key)
        let results = await task.value
        if results == nil, searches[key] == task { searches[key] = nil }
        guard key == currentKey, shownKey != key || searchFailed else { return }
        shownKey = key
        searchFailed = results == nil
        options = results?.options ?? []
        activeIndex = 0
        if let results {
            appModel.record(CatalogSearched(
                surface: .quickAdd, resultCount: results.options.count, queryLength: key.text.unicodeScalars.count,
                filterCount: key.setCode == nil ? 0 : 1, substringMatches: results.substringMatches,
                durationMs: results.durationMs))
        }
        await loadOwnedCounts()
    }

    /// The prints a set-and-number text names, then the name search's cards, at most 8 and
    /// each card once; nil when the catalog could not be read.
    private func perform(_ key: Key) async -> Results? {
        guard let nameSearch, let effective = appModel.effectiveCatalog, let catalog = appModel.catalog else { return nil }
        let clock = ContinuousClock()
        let start = clock.now
        do {
            var options: [Option] = []
            if key.text.wholeMatch(of: Self.setAndNumberPattern) != nil, let catalogSearch = appModel.catalogSearch {
                for base in try await catalogSearch.printsBySetAndNumber(key.text)
                where key.setCode.map({ TextCase.lower(base.setCode) == TextCase.lower($0) }) ?? true {
                    guard let print = try await effective.print(id: base.id),
                          !options.contains(where: { $0.oracleID == base.oracleID })
                    else { continue }
                    let printCount = try await catalog.card(id: base.oracleID)?.printCount ?? 1
                    options.append(Option(oracleID: base.oracleID, printCount: printCount, print: print))
                }
            }
            let page = try await nameSearch(key.text, CatalogSearchFilters(setCode: key.setCode), Self.maxOptions)
            let prints = try await effective.prints(ids: Set(page.rows.map(\.representativePrintID)))
            for row in page.rows where !options.contains(where: { $0.oracleID == row.oracleID }) {
                guard let print = prints[row.representativePrintID] else { continue }
                options.append(Option(oracleID: row.oracleID, printCount: row.printCount, print: print))
            }
            let elapsed = start.duration(to: clock.now)
            return Results(
                options: Array(options.prefix(Self.maxOptions)), substringMatches: page.substringOnlyCount,
                durationMs: Int((elapsed / .milliseconds(1)).rounded()))
        } catch {
            return nil
        }
    }

    /// Reads the options' owned counts again after each commit, until the sheet goes away, so an
    /// add from the Full Form or anywhere else shows at once.
    func observeChanges() async {
        guard let collection = appModel.collection else { return }
        for await _ in collection.changes() {
            await loadOwnedCounts()
        }
    }

    /// Reads the options' owned counts; an answer older than the newest read is dropped.
    private func loadOwnedCounts() async {
        countsGeneration += 1
        let generation = countsGeneration
        let ids = options.map(\.oracleID)
        guard let ownedCountLookup, !ids.isEmpty, let counts = try? await ownedCountLookup(ids),
              generation == countsGeneration
        else { return }
        for (id, count) in counts { ownedCounts[id] = count.copies }
    }

    /// "Owned: {n}" or "Not Owned"; nil until the count is known.
    func ownedText(for option: Option) -> String? {
        ownedCounts[option.oracleID].map(CatalogSearchModel.ownedText)
    }

    /// A tap on an option makes it the one Return and Add add.
    func choose(_ option: Option) {
        if let index = options.firstIndex(of: option) { activeIndex = index }
    }

    var activeOption: Option? { options.indices.contains(activeIndex) ? options[activeIndex] : nil }

    /// Other Prints: the active card's prints in the set.
    func showOtherPrints() async {
        guard let option = activeOption, let effective = appModel.effectiveCatalog,
              let prints = try? await effective.prints(oracleID: option.oracleID),
              option == activeOption
        else { return }
        let setCode = settings.setCode.map(TextCase.lower)
        otherPrints = OtherPrints(
            option: option, prints: prints.filter { setCode == nil || TextCase.lower($0.base.setCode) == setCode })
    }

    func closeOtherPrints() { otherPrints = nil }

    // MARK: Adding

    /// Return, or Add: queues one add of the active option's print, or, while the current
    /// text's results are pending, of the first option they bring. Answers the queued add;
    /// nil when there is nothing to add.
    @discardableResult
    func submit() -> Task<Void, Never>? {
        let pressed: Pressed
        if let option = activeOption, shownKey == currentKey {
            pressed = .option(option)
        } else if let key = currentKey, shownKey != key || searchFailed {
            pendingSettle?.cancel()
            pendingSettle = nil
            let task = search(key)
            Task { await self.load(key) }
            pressed = .search(key, task)
        } else {
            return nil
        }
        return enqueue(pressed)
    }

    /// Adds `print` (an Other Prints row) with the settings.
    @discardableResult
    func add(_ print: EffectivePrint, oracleID: UUID) -> Task<Void, Never> {
        enqueue(.option(Option(oracleID: oracleID, printCount: 1, print: print)))
    }

    private func enqueue(_ pressed: Pressed) -> Task<Void, Never> {
        let pressedText = text
        let pressedSettings = settings
        let previous = addQueue
        let task = Task {
            await previous?.value
            let print: EffectivePrint
            switch pressed {
            case let .option(option):
                print = option.print
            case let .search(key, search):
                _ = await search.value
                await load(key)
                guard key == currentKey, shownKey == key, let first = options.first else { return }
                print = first.print
            }
            await save(print, pressedText: pressedText, settings: pressedSettings)
        }
        addQueue = task
        return task
    }

    private func save(_ print: EffectivePrint, pressedText: String, settings: Settings) async {
        guard let collection = appModel.collection else { return }
        message = nil
        guard !settings.foil || print.offers(.foil) else {
            message = Self.foilRefusal(print.base)
            return
        }
        let request = AddCopiesRequest(
            identity: .print(print.id), finish: settings.foil ? .exactly(.foil) : .printDefault,
            condition: settings.condition, source: .quickAdd)
        do {
            let result = try await collection.add(request)
            appModel.record(CopyAdded(source: .quickAdd, count: 1, result: result, condition: settings.condition))
            log.insert(LogRow(
                id: nextRowID, print: print.base, finish: result.finish, condition: settings.condition,
                owned: result.printCopyCount ?? 1, copyIDs: result.addedCopyIDs, state: .added), at: 0)
            nextRowID += 1
            if text == pressedText { selectionRequests += 1 }
            await loadOwnedCounts()
        } catch CollectionError.finishNotOffered(.foil) {
            message = Self.foilRefusal(print.base)
        } catch {
            message = CardDetailModel.addFailedMessage(print.base)
        }
    }

    /// "{SET} #{number} has no foil finish. Choose another print, or set Finish to Print Default."
    static func foilRefusal(_ print: CatalogPrint) -> String {
        "\(print.title) has no foil finish. Choose another print, or set Finish to Print Default."
    }

    // MARK: Undo

    /// Undo on the log row `rowID`: marks it with the outcome and records `undo`; a failure
    /// keeps its Undo and says so in the status line.
    func undo(_ rowID: Int) async {
        guard let collection = appModel.collection, let index = log.firstIndex(where: { $0.id == rowID }),
              log[index].canUndo
        else { return }
        let row = log[index]
        log[index].state = .undoing
        message = nil
        let state: LogRow.State
        do {
            let outcome = try await collection.undoAdd(copyIDs: row.copyIDs)
            appModel.record(Undo(source: .quickAdd, removed: outcome.removed, changed: outcome.changed, missing: outcome.missing))
            state = outcome.removed > 0 ? .removed : outcome.changed > 0 ? .changed : .missing
        } catch {
            message = AddOneModel.undoFailed(label: CardDetailModel.printLabel(row.print))
            state = .added
        }
        if let index = log.firstIndex(where: { $0.id == rowID }) { log[index].state = state }
        await loadOwnedCounts()
    }
}
