// Catalog refresh in Settings (change add-ios-catalog-and-collection, Decisions 7 and 8, and
// Global Constraints, "App Strings"): the refresher's status as a sentence and Refresh Now,
// which is enabled only when a collection print is due and no run, back-off hour, or network
// wait is under way. The section has the refresher look at the collection when it opens and
// 100 ms after each commit while it is shown, so a print added since a run is due. Dates are
// the medium style of en-US and times the short style, in the phone's time zone; a time that is
// not today reads "{date} at {time}". Each run Refresh Now starts is recorded as refresh_done
// by AppModel.
import Combine
import GrimoireCollection
import GrimoireData
import Observation
import SwiftUI

/// The section's state: the refresher's status as it changes, and whether Refresh Now is running.
@MainActor @Observable
final class CatalogRefreshModel {
    static let changeDebounce: Duration = .milliseconds(100)

    private(set) var status: RefreshStatus?
    private(set) var refreshing = false
    var now: Date

    @ObservationIgnored private let refresher: CatalogRefresher
    @ObservationIgnored private let collection: CollectionService?
    @ObservationIgnored private let clock: @Sendable () -> Date
    @ObservationIgnored private let sleep: @Sendable (Duration) async throws -> Void
    @ObservationIgnored private var pendingLook: Task<Void, Never>?

    init(
        refresher: CatalogRefresher, collection: CollectionService?, now: @escaping @Sendable () -> Date = { Date() },
        sleep: @escaping @Sendable (Duration) async throws -> Void = { try await Task.sleep(for: $0) }
    ) {
        self.refresher = refresher
        self.collection = collection
        clock = now
        self.sleep = sleep
        self.now = now()
    }

    var display: CatalogRefreshSection.Display? { status.map { CatalogRefreshSection.display($0, now: now) } }

    /// Looks at the collection, so a print added since the refresher last did is due, then
    /// follows the refresher's status until the section goes away.
    func followStatus() async {
        await refresher.lookAtCollection()
        for await update in await refresher.statusUpdates() {
            status = update
            now = clock()
        }
    }

    /// Looks at the collection again 100 ms after the last commit to it, until the section
    /// goes away, so Refresh Now turns on for a print added while it is shown.
    func followCollection() async {
        guard let collection else { return }
        for await _ in collection.changes() {
            pendingLook?.cancel()
            let sleep = sleep, refresher = refresher
            pendingLook = Task {
                do { try await sleep(Self.changeDebounce) } catch { return }
                await refresher.lookAtCollection()
            }
        }
        pendingLook?.cancel()
    }

    func refreshNow() async {
        refreshing = true
        _ = await refresher.refreshNow()
        refreshing = false
    }
}

struct CatalogRefreshSection: View {
    @State private var model: CatalogRefreshModel

    init(refresher: CatalogRefresher, collection: CollectionService?) {
        _model = State(initialValue: CatalogRefreshModel(refresher: refresher, collection: collection))
    }

    struct Display: Equatable {
        let status: String
        let refreshNowEnabled: Bool
        /// Shown under Refresh Now when it is disabled until a print falls due.
        let note: String?
    }

    static let neverRefreshed = "Never refreshed."

    /// The sentence and Refresh Now's state for `status` at `now`.
    static func display(_ status: RefreshStatus, now: Date, timeZone: TimeZone = .current) -> Display {
        let locale = Locale(identifier: "en_US")
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = timeZone
        calendar.locale = locale
        let dateStyle = Date.FormatStyle(date: .abbreviated, time: .omitted, locale: locale, calendar: calendar, timeZone: timeZone)
        let timeStyle = Date.FormatStyle(date: .omitted, time: .shortened, locale: locale, calendar: calendar, timeZone: timeZone)
        /// A time today, or the date and time on another day.
        func moment(_ date: Date) -> String {
            let time = date.formatted(timeStyle)
            return calendar.isDate(date, inSameDayAs: now) ? time : "\(date.formatted(dateStyle)) at \(time)"
        }
        func count(_ value: Int, _ noun: String) -> String {
            "\(value.formatted(.number.locale(locale))) \(noun)\(value == 1 ? "" : "s")"
        }

        switch status {
        case .neverRefreshed:
            return Display(status: neverRefreshed, refreshNowEnabled: false, note: nil)
        case let .idle(lastCompleted, updated, nextDue):
            var sentence = neverRefreshed
            if let lastCompleted {
                let day = calendar.isDate(lastCompleted, inSameDayAs: now) ? "today" : lastCompleted.formatted(dateStyle)
                sentence = "Refreshed \(day) at \(lastCompleted.formatted(timeStyle)). \(count(updated, "card")) updated."
            }
            guard let nextDue else { return Display(status: sentence, refreshNowEnabled: false, note: nil) }
            guard nextDue > now else { return Display(status: sentence, refreshNowEnabled: true, note: nil) }
            return Display(status: sentence, refreshNowEnabled: false, note: "Next refresh after \(moment(nextDue))")
        case let .running(done, total):
            return Display(
                status: "Refreshing \(done.formatted(.number.locale(locale))) of \(count(total, "card")).",
                refreshNowEnabled: false, note: nil)
        case .waitingForNetwork:
            return Display(status: "Waiting for a network.", refreshNowEnabled: false, note: nil)
        case let .backingOff(until, rateLimited):
            let reason = rateLimited ? "Scryfall asked Grimoire to slow down." : "Couldn't refresh."
            return Display(
                status: "\(reason) Will try again after \(moment(until)).", refreshNowEnabled: false, note: nil)
        }
    }

    var body: some View {
        let display = model.display
        Section {
            Text(display?.status ?? "")
            Button("Refresh Now") { Task { await model.refreshNow() } }
                .disabled(model.refreshing || display?.refreshNowEnabled != true)
        } footer: {
            if let note = display?.note { Text(note) }
        }
        .task { await model.followStatus() }
        .task { await model.followCollection() }
        // A print falls due with no new status: look again each minute.
        .onReceive(Timer.publish(every: 60, on: .main, in: .common).autoconnect()) { model.now = $0 }
    }
}
