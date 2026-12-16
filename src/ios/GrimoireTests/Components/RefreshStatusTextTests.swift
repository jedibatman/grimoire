// The refresh status in Settings (change add-ios-catalog-and-collection, Global Constraints,
// "App Strings", and Decision 8): each RefreshStatus gives its sentence, with dates in the
// medium style of en-US and times in the short style, and Refresh Now is enabled only when a
// collection print is due and no run or back-off is under way. A time that is not today reads
// with its date.
import Foundation
import GrimoireData
import Testing

@testable import Grimoire

struct RefreshStatusTextTests {
    /// 2026-12-08T15:00:00Z.
    static let now = Date(timeIntervalSince1970: 1_796_742_000)
    static let utc = TimeZone(identifier: "UTC")!
    /// The narrow no-break space the short time style puts before AM and PM.
    static let space = "\u{202F}"

    static func at(_ text: String) -> Date { try! Date(text, strategy: .iso8601) }

    static func display(_ status: RefreshStatus, now: Date = now, timeZone: TimeZone = utc) -> CatalogRefreshSection.Display {
        CatalogRefreshSection.display(status, now: now, timeZone: timeZone)
    }

    @Test func neverRefreshed() {
        #expect(Self.display(.neverRefreshed) == .init(status: "Never refreshed.", refreshNowEnabled: false, note: nil))
        #expect(Self.display(.idle(lastCompleted: nil, updated: 0, nextDue: nil))
            == .init(status: "Never refreshed.", refreshNowEnabled: false, note: nil))
        // Never refreshed, with a print due now: Refresh Now is offered.
        #expect(Self.display(.idle(lastCompleted: nil, updated: 0, nextDue: Self.now))
            == .init(status: "Never refreshed.", refreshNowEnabled: true, note: nil))
    }

    @Test func refreshedToday() {
        let status = RefreshStatus.idle(
            lastCompleted: Self.at("2026-12-08T10:05:00Z"), updated: 12, nextDue: Self.at("2026-12-09T10:05:00Z"))
        #expect(Self.display(status) == .init(
            status: "Refreshed today at 10:05\(Self.space)AM. 12 cards updated.",
            refreshNowEnabled: false,
            note: "Next refresh after Dec 9, 2026 at 10:05\(Self.space)AM"))
    }

    @Test func aNextRefreshLaterTodayReadsWithItsTimeOnly() {
        let status = RefreshStatus.idle(
            lastCompleted: Self.at("2026-12-07T16:20:00Z"), updated: 4, nextDue: Self.at("2026-12-08T16:20:00Z"))
        #expect(Self.display(status) == .init(
            status: "Refreshed Dec 7, 2026 at 4:20\(Self.space)PM. 4 cards updated.",
            refreshNowEnabled: false,
            note: "Next refresh after 4:20\(Self.space)PM"))
    }

    @Test func refreshedOnAnEarlierDayWithAPrintDue() {
        let status = RefreshStatus.idle(lastCompleted: Self.at("2026-12-04T09:30:00Z"), updated: 1, nextDue: Self.at("2026-12-05T09:30:00Z"))
        #expect(Self.display(status) == .init(
            status: "Refreshed Dec 4, 2026 at 9:30\(Self.space)AM. 1 card updated.", refreshNowEnabled: true, note: nil))
    }

    @Test func todayFollowsTheTimeZone() {
        // 04:30Z on Dec 8 is 11:30 PM on Dec 7 in New York, where it is 10:00 AM on Dec 8.
        let status = RefreshStatus.idle(lastCompleted: Self.at("2026-12-08T04:30:00Z"), updated: 3, nextDue: nil)
        let newYork = TimeZone(identifier: "America/New_York")!
        #expect(Self.display(status, timeZone: newYork).status == "Refreshed Dec 7, 2026 at 11:30\(Self.space)PM. 3 cards updated.")
        #expect(Self.display(status).status == "Refreshed today at 4:30\(Self.space)AM. 3 cards updated.")
    }

    @Test func running() {
        #expect(Self.display(.running(done: 75, total: 150))
            == .init(status: "Refreshing 75 of 150 cards.", refreshNowEnabled: false, note: nil))
        #expect(Self.display(.running(done: 0, total: 1)).status == "Refreshing 0 of 1 card.")
    }

    @Test func waitingForNetwork() {
        #expect(Self.display(.waitingForNetwork) == .init(status: "Waiting for a network.", refreshNowEnabled: false, note: nil))
    }

    @Test func backingOffDisablesRefreshNowAndSaysWhenItTriesAgain() {
        let until = Self.at("2026-12-08T15:40:00Z")
        #expect(Self.display(.backingOff(until: until, rateLimited: true)) == .init(
            status: "Scryfall asked Grimoire to slow down. Will try again after 3:40\(Self.space)PM.",
            refreshNowEnabled: false, note: nil))
        #expect(Self.display(.backingOff(until: until, rateLimited: false)) == .init(
            status: "Couldn't refresh. Will try again after 3:40\(Self.space)PM.", refreshNowEnabled: false, note: nil))
    }

    @Test func aBackOffThatEndsTomorrowReadsWithItsDate() {
        let now = Self.at("2026-12-08T23:30:00Z")
        let until = Self.at("2026-12-09T00:30:00Z")
        #expect(Self.display(.backingOff(until: until, rateLimited: true), now: now).status
            == "Scryfall asked Grimoire to slow down. Will try again after Dec 9, 2026 at 12:30\(Self.space)AM.")
        #expect(Self.display(.backingOff(until: until, rateLimited: false), now: now).status
            == "Couldn't refresh. Will try again after Dec 9, 2026 at 12:30\(Self.space)AM.")
    }
}
