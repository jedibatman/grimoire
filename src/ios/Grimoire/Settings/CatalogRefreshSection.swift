// Catalog refresh in Settings (change add-ios-catalog-and-collection, Decisions 7 and 8, and
// Global Constraints, "App Strings"): the refresher's status as a sentence and Refresh Now,
// which is enabled only when a collection print is due and no run, back-off hour, or network
// wait is under way. Dates are the medium style of en-US and times the short style, in the
// phone's time zone; a time that is not today reads "{date} at {time}". Each run Refresh Now starts is recorded as refresh_done by AppModel.
import Combine
import GrimoireData
import SwiftUI

struct CatalogRefreshSection: View {
    let refresher: CatalogRefresher

    @State private var status: RefreshStatus?
    @State private var refreshing = false
    @State private var now = Date()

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
        let display = status.map { Self.display($0, now: now) }
        Section {
            Text(display?.status ?? "")
            Button("Refresh Now") {
                refreshing = true
                Task {
                    _ = await refresher.refreshNow()
                    refreshing = false
                }
            }
            .disabled(refreshing || display?.refreshNowEnabled != true)
        } footer: {
            if let note = display?.note { Text(note) }
        }
        .task {
            for await update in await refresher.statusUpdates() {
                status = update
                now = Date()
            }
        }
        // A print falls due with no new status: look again each minute.
        .onReceive(Timer.publish(every: 60, on: .main, in: .common).autoconnect()) { now = $0 }
    }
}
