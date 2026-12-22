// Card detail's model (change add-ios-catalog-and-collection, task 10.2, Decisions 5, 8, 15,
// and 19): prices in the USD group, else the EUR group, else "No Price", rounded half up; one
// price date, the oldest among the prints shown, with a warning past 7 days; the note for a
// print Scryfall no longer lists; opening the card queues its prints for refresh, records the
// view, and records one card_viewed; owned counts show nothing until known; and without the
// user database the screen offers nothing to add; a failed add raises "Couldn't add …"; the
// print shown at the top; and the Legality section. The clock is fixed.
import Foundation
import GRDB
import GrimoireCollection
import GrimoireData
import GrimoireEvents
import Synchronization
import Testing

@testable import Grimoire

/// A clock the test sets.
final class FixedClock: Sendable {
    private let date: Mutex<Date>

    init(_ text: String) { date = Mutex(try! Date(text, strategy: .iso8601)) }

    var now: @Sendable () -> Date { { [self] in date.withLock { $0 } } }

    func set(_ text: String) { date.withLock { $0 = try! Date(text, strategy: .iso8601) } }
}

@MainActor
struct CardDetailModelTests {
    static let utc = TimeZone(identifier: "UTC")!

    let fixture: SearchModelFixture
    let clock = FixedClock("2026-12-01T12:00:00Z")

    init() throws {
        fixture = try SearchModelFixture()
    }

    private func model(_ appModel: AppModel, representative: UUID? = nil) -> CardDetailModel {
        CardDetailModel(
            appModel: appModel, oracleID: SearchModelFixture.emberOracle, representativePrintID: representative,
            source: .search, now: clock.now, timeZone: Self.utc)
    }

    private func print(_ model: CardDetailModel, _ id: UUID) throws -> EffectivePrint {
        try #require(model.prints.first { $0.id == id })
    }

    @Test func pricesShowTheUSDGroupElseTheEURGroupElseNoPrice() async throws {
        let model = model(try fixture.appModel())
        await model.open()
        #expect(model.prints.map(\.id) == SearchModelFixture.emberPrints)
        #expect(CardDetailModel.priceLines(try print(model, SearchModelFixture.emberNew)) == [
            .init(label: "Nonfoil", value: "$1,234.57"), .init(label: "Foil", value: "$2.00"),
        ])
        #expect(CardDetailModel.priceLines(try print(model, SearchModelFixture.emberEUR)) == [
            .init(label: "Nonfoil", value: "€0.90"),
        ])
        #expect(CardDetailModel.priceLines(try print(model, SearchModelFixture.emberNoPrice)).isEmpty)
        #expect(CardDetailModel.noPrice == "No Price")
    }

    @Test func eachPrintRowNamesItsSetNumberAndRelease() async throws {
        let model = model(try fixture.appModel())
        await model.open()
        let newest = try print(model, SearchModelFixture.emberNew)
        #expect(CardDetailModel.printTitle(newest.base) == "TSB #7")
        #expect(model.releaseDateText(newest.base) == "Feb 9, 2024")
        #expect(model.releaseDateText(try print(model, SearchModelFixture.emberEUR).base) == "Jul 16, 2010")
        // With no representative given, the search's: the newest released print that is not special.
        #expect(model.representativePrint?.id == SearchModelFixture.emberNew)
        #expect(model.card?.name == "Ember Spark")
        #expect(model.symbolTable.symbol("{R}")?.english == "one red mana")
        #expect(model.symbolTable.symbol("{U}")?.english == "one blue mana")
    }

    @Test func theRepresentativeIsTheOneGivenWhenItIsAPrintOfTheCard() async throws {
        let model = model(try fixture.appModel(), representative: SearchModelFixture.emberEUR)
        await model.open()
        #expect(model.representativePrint?.id == SearchModelFixture.emberEUR)
    }

    // MARK: The shown print (change improve-ios-card-detail, Decision 1)

    @Test func theRepresentativeIsShownUntilAnotherPrintIsTapped() async throws {
        let model = model(try fixture.appModel())
        await model.open()
        #expect(model.shownPrintID == nil)
        #expect(model.shownPrint?.id == SearchModelFixture.emberNew)
        #expect(model.prints.filter(model.isShown).map(\.id) == [SearchModelFixture.emberNew])

        model.show(try print(model, SearchModelFixture.emberEUR))
        #expect(model.shownPrint?.id == SearchModelFixture.emberEUR)
        #expect(model.prints.filter(model.isShown).map(\.id) == [SearchModelFixture.emberEUR])
        #expect(model.representativePrint?.id == SearchModelFixture.emberNew)

        // A reread gives the shown print its new prices and keeps it shown.
        try await fixture.addPresentOverlay(SearchModelFixture.emberEUR, fetchedAt: "2026-11-30T12:00:00Z")
        await model.collectionChanged()
        #expect(model.shownPrint?.id == SearchModelFixture.emberEUR)
        #expect(model.shownPrint?.prices.usd == 1)
    }

    @Test func showingPrintsRecordsNoEvent() async throws {
        let model = model(try fixture.appModel())
        await model.open()
        let opened = try await Fixture.events(fixture.log).map(\.name)
        for id in [SearchModelFixture.emberEUR, SearchModelFixture.emberSpecial, SearchModelFixture.emberNew] {
            model.show(try print(model, id))
        }
        let after = try await Fixture.events(fixture.log).map(\.name)
        #expect(after == opened)
        #expect(after.filter { $0 == "card_viewed" }.count == 1)
    }

    @Test func showingAPrintIsAnnouncedByItsTitle() async throws {
        let model = model(try fixture.appModel())
        await model.open()
        #expect(CardDetailModel.showingAnnouncement(try print(model, SearchModelFixture.emberNew).base) == "Showing TSB #7.")
    }

    // MARK: Legality (change improve-ios-card-detail, Decision 2)

    @Test func theCardsLegalityListsEveryFormatAndTheDataDate() async throws {
        let model = model(try fixture.appModel())
        #expect(model.legality == nil)
        await model.open()
        guard case .list(let rows, let asOf) = model.legality else {
            Issue.record("No legality list: \(String(describing: model.legality))")
            return
        }
        #expect(rows.map(\.format) == CardLegality.formats)
        #expect(rows.filter { $0.status == .legal }.map(\.id) == ["modern", "commander"])
        #expect(rows.filter { $0.status == .notLegal }.count == 11)
        #expect(asOf == "Catalog data as of Nov 27, 2026.")
    }

    @Test func aCardNotYetReleasedShowsNoLegality() async throws {
        clock.set("2009-01-01T12:00:00Z")
        let model = model(try fixture.appModel())
        await model.open()
        #expect(model.card != nil)
        #expect(model.legality == nil)
    }

    @Test func withoutTheCatalogThereIsNoLegality() async throws {
        let model = model(try Fixture.appModel(
            catalog: { throw Fixture.Failure() }, userDatabase: { try .inMemory() }, eventLog: { try Fixture.eventLog() }))
        await model.open()
        #expect(model.failed)
        #expect(model.legality == nil)
    }

    @Test func eachLegalityStateHasItsSection() {
        let rows = CardLegality.rows([:])
        let data = SearchModelFixture.sourceUpdatedAt
        #expect(CardDetailModel.legalitySection(
            rows: rows, state: .refreshPending(firstRelease: "2026-11-27"), catalogDataAsOf: data)
            == .pending("Legality isn't shown because the catalog data, from Nov 27, 2026, may predate this card's release on "
                + "Nov 27, 2026. An app update with newer catalog data will show it."))
        #expect(CardDetailModel.legalitySection(
            rows: rows, state: .refreshPending(firstRelease: "2026-11-28"), catalogDataAsOf: data)
            == .pending("Legality isn't shown because the catalog data, from Nov 27, 2026, may predate this card's release on "
                + "Nov 28, 2026. An app update with newer catalog data will show it."))
        #expect(CardDetailModel.legalitySection(rows: rows, state: .releasePending, catalogDataAsOf: data) == nil)
        #expect(CardDetailModel.legalitySection(rows: rows, state: .current, catalogDataAsOf: data)
            == .list(rows: rows, asOf: "Catalog data as of Nov 27, 2026."))
        // The date is the data's UTC day, which is still the 26th in America.
        #expect(CardDetailModel.legalitySection(rows: rows, state: .current, catalogDataAsOf: "2026-11-27T00:30:00Z")
            == .list(rows: rows, asOf: "Catalog data as of Nov 27, 2026."))
        for unknown in [nil, "2026-11-27"] {
            #expect(CardDetailModel.legalitySection(rows: rows, state: .current, catalogDataAsOf: unknown)
                == .list(rows: rows, asOf: nil))
        }
    }

    @Test func voiceOverReadsALegalityRowAsItsFormatAndStatus() {
        let rows = CardLegality.rows(["modern": .legal])
        #expect(rows.filter { ["modern", "standard"].contains($0.id) }.map(CardDetailModel.legalityAccessibilityLabel)
            == ["Standard, Not legal", "Modern, Legal"])
    }

    // MARK: Prices

    @Test func thePriceDateIsTheOldestAmongThePrintsShown() async throws {
        let model = model(try fixture.appModel())
        await model.open()
        // Only one print refreshed: the others still carry the bundled date.
        try await fixture.addPresentOverlay(SearchModelFixture.emberNew, fetchedAt: "2026-11-30T12:00:00Z")
        await model.collectionChanged()
        #expect(model.priceDateText == "Prices as of Nov 27, 2026.")

        try await fixture.addPresentOverlay(SearchModelFixture.emberSpecial, fetchedAt: "2026-11-30T12:00:00Z")
        try await fixture.addPresentOverlay(SearchModelFixture.emberEUR, fetchedAt: "2026-11-29T12:00:00Z")
        try await fixture.addPresentOverlay(SearchModelFixture.emberNoPrice, fetchedAt: "2026-11-28T08:00:00Z")
        await model.collectionChanged()
        #expect(model.priceDateText == "Prices as of Nov 28, 2026.")
    }

    @Test func sevenDaysExactlyShowsNoWarningAndEightDaysDoes() async throws {
        for id in SearchModelFixture.emberPrints {
            try await fixture.addPresentOverlay(id, fetchedAt: "2026-12-01T12:00:00Z")
        }
        let model = model(try fixture.appModel())
        await model.open()
        clock.set("2026-12-08T12:00:00Z")
        #expect(model.priceDateText == "Prices as of Dec 1, 2026.")
        #expect(model.priceWarning == nil)
        clock.set("2026-12-09T12:00:00Z")
        #expect(model.priceWarning == "Prices may be out of date.")
    }

    @Test func aPrintScryfallNoLongerListsSaysSo() async throws {
        try await fixture.addMissingOverlay(SearchModelFixture.emberNoPrice, fetchedAt: "2026-11-30T12:00:00Z")
        let model = model(try fixture.appModel())
        await model.open()
        #expect(CardDetailModel.missingNote(try print(model, SearchModelFixture.emberNoPrice))
            == "Scryfall no longer lists this printing.")
        #expect(CardDetailModel.missingNote(try print(model, SearchModelFixture.emberNew)) == nil)
    }

    @Test func openingTheCardOnlineRefreshesItsPrintsRecordsTheViewAndOneCardViewed() async throws {
        let transport = StubTransport()
        let appModel = try fixture.appModel(transport: transport, network: TestNetworkStatus(available: true))
        let model = model(appModel)
        await model.open()
        await model.open()
        await model.refreshWork?.value
        // The refresher starts its run after `refresh` returns; wait for the run's request.
        try await waitUntil { transport.requests.contains { $0.httpMethod == "POST" } }

        let posts = transport.requests.filter { $0.httpMethod == "POST" }
        #expect(posts.count == 1)
        let body = try #require(try JSONSerialization.jsonObject(with: posts.first?.httpBody ?? Data()) as? [String: Any])
        let identifiers = try #require(body["identifiers"] as? [[String: String]])
        #expect(Set(identifiers.compactMap { $0["id"] }) == Set(SearchModelFixture.emberPrints.map { $0.uuidString.lowercased() }))

        let user = try #require(appModel.userDatabase)
        #expect(try await RecentCardViews(user: user).recent() == [SearchModelFixture.emberOracle])

        let viewed = try await fixture.events(named: "card_viewed")
        #expect(viewed.count == 1)
        #expect(viewed.first?["source"] as? String == "search")
        #expect(viewed.first?["print_count"] as? Int == 4)
        #expect(viewed.first?["online"] as? Bool == true)
        #expect(viewed.first.map { Set($0.keys) } == ["source", "print_count", "online"])
    }

    @Test func openingTheCardOfflineRecordsItAsOffline() async throws {
        let model = model(try fixture.appModel())
        await model.open()
        let viewed = try await fixture.events(named: "card_viewed")
        #expect(viewed.first?["online"] as? Bool == false)
    }

    @Test func aPrintsCountIsNothingUntilTheIndexLoadsThenItsCount() async throws {
        let appModel = try fixture.appModel()
        let lookup = OwnedCountProbe(try #require(appModel.collection))
        lookup.hold()
        let model = CardDetailModel(
            appModel: appModel, oracleID: SearchModelFixture.emberOracle, source: .search,
            now: clock.now, timeZone: Self.utc, ownedCounts: lookup.function)
        let opening = Task { await model.open() }
        try await waitUntil { lookup.heldCount == 1 }
        // The prints show while the index has not answered, with no count.
        #expect(model.prints.count == 4)
        #expect(model.ownedText(for: SearchModelFixture.emberEUR) == nil)
        lookup.release()
        await opening.value
        #expect(model.ownedText(for: SearchModelFixture.emberEUR) == "Not Owned")

        let collection = try #require(appModel.collection)
        _ = try await collection.add(AddCopiesRequest(identity: .print(SearchModelFixture.emberEUR), source: .search))
        await model.collectionChanged()
        #expect(model.ownedText(for: SearchModelFixture.emberEUR) == "Owned: 1")
        #expect(model.ownedText(for: SearchModelFixture.emberNew) == "Not Owned")
    }

    @Test func aCountThatAnswersLateDoesNotReplaceANewerOne() async throws {
        let appModel = try fixture.appModel()
        let collection = try #require(appModel.collection)
        let held = HeldFirstRead()
        let opened = Mutex(false)
        let model = CardDetailModel(
            appModel: appModel, oracleID: SearchModelFixture.emberOracle, source: .search,
            now: clock.now, timeZone: Self.utc, ownedCounts: { ids in
                let counts = try await collection.ownedCounts(oracleIDs: ids)
                if opened.withLock({ $0 }) { await held.pass() }
                return counts
            })
        await model.open()
        opened.withLock { $0 = true }
        let first = Task { await model.collectionChanged() }
        try await waitUntil { held.calls == 1 }               // the first reread has read no copies
        _ = try await collection.add(AddCopiesRequest(identity: .print(SearchModelFixture.emberEUR), source: .search))
        await model.collectionChanged()
        #expect(model.ownedText(for: SearchModelFixture.emberEUR) == "Owned: 1")
        held.release()
        await first.value
        #expect(model.ownedText(for: SearchModelFixture.emberEUR) == "Owned: 1")
    }

    @Test func aBurstOfChangesRereadsOnce100MillisecondsAfterTheLast() async throws {
        let appModel = try fixture.appModel()
        let collection = try #require(appModel.collection)
        let reads = Mutex(0)
        let sleeper = ManualSleeper()
        let model = CardDetailModel(
            appModel: appModel, oracleID: SearchModelFixture.emberOracle, source: .search,
            now: clock.now, timeZone: Self.utc, sleep: sleeper.sleep, ownedCounts: { ids in
                reads.withLock { $0 += 1 }
                return try await collection.ownedCounts(oracleIDs: ids)
            })
        await model.open()
        let observing = Task { await model.observeChanges() }
        defer { observing.cancel() }
        try await Task.sleep(for: .milliseconds(100))         // let the observation start

        _ = try await collection.add(AddCopiesRequest(identity: .print(SearchModelFixture.emberEUR), source: .search))
        try await waitUntil { sleeper.pending == [.milliseconds(100)] }
        _ = try await collection.add(AddCopiesRequest(identity: .print(SearchModelFixture.emberEUR), source: .search))
        try await Task.sleep(for: .milliseconds(100))
        #expect(sleeper.pending.count == 1)                   // the second change restarted the wait
        #expect(reads.withLock { $0 } == 1)
        sleeper.resumeAll()
        try await waitUntil { model.ownedText(for: SearchModelFixture.emberEUR) == "Owned: 2" }
        #expect(reads.withLock { $0 } == 2)                   // the open and one reread
    }

    @Test func withoutTheUserDatabaseEveryPrintShowsBundledPricesAndNothingToAdd() async throws {
        let appModel = try fixture.appModel(userDatabase: false)
        let model = model(appModel)
        await model.open()
        #expect(model.prints.count == 4)
        #expect(CardDetailModel.priceLines(try print(model, SearchModelFixture.emberNew)).first?.value == "$1,234.57")
        #expect(model.priceDateText == "Prices as of Nov 27, 2026.")
        for id in SearchModelFixture.emberPrints {
            #expect(model.ownedText(for: id) == nil)
        }
        #expect(!model.canAdd)
        #expect(model.refreshWork == nil)
    }

    @Test func addToCollectionSavesTheFormAndRaisesAToastWithoutUndo() async throws {
        let appModel = try fixture.appModel()
        let model = model(appModel)
        await model.open()
        #expect(model.canAdd)
        let saved = await model.addToCollection(
            print: try print(model, SearchModelFixture.emberNew), finish: .foil, condition: .lightPlayed,
            notes: "  binder  ", count: 3)
        #expect(saved)
        let toast = try #require(appModel.toasts.current)
        #expect(toast.message == "Added 3 Ember Spark (TSB #7). You now own 3.")
        #expect(toast.action == nil)

        let copies = try await Fixture.copies(try #require(appModel.userDatabase))
        #expect(copies.count == 3)
        #expect(copies.allSatisfy { $0.finish == .foil && $0.condition == .lightPlayed && $0.notes == "binder" })
        let added = try await fixture.events(named: "copy_added")
        #expect(added.count == 1)
        #expect(added.first?["source"] as? String == "search")
        #expect(added.first?["count"] as? Int == 3)
        #expect(added.first?["finish"] as? String == "foil")
        #expect(added.first?["condition"] as? String == "light_played")
        #expect(added.first?["finish_fell_back"] as? Bool == false)
    }

    @Test func aFailedAddToCollectionRaisesCouldntAddAndRecordsNoCopyAdded() async throws {
        let appModel = try fixture.appModel()
        let model = model(appModel)
        await model.open()
        try await fixture.user.writer.write { db in
            try db.execute(sql: "CREATE TEMP TRIGGER refuse_insert BEFORE INSERT ON copies BEGIN SELECT RAISE(ABORT, 'refused'); END")
        }
        let saved = await model.addToCollection(
            print: try print(model, SearchModelFixture.emberNew), finish: .nonfoil, condition: .nearMint, notes: "", count: 2)
        #expect(!saved)
        let toast = try #require(appModel.toasts.current)
        #expect(toast.message == "Couldn't add Ember Spark (TSB #7). Try again.")
        #expect(toast.key == "add-to-collection")
        #expect(toast.action == nil)
        #expect(try await fixture.events(named: "copy_added").isEmpty)
        #expect(try await Fixture.copies(fixture.user).isEmpty)
    }

    /// Card detail and Choose Printing open a print's enlarged image through one builder: its
    /// `large` image, titled `{card name}, {SET} #{number}`.
    @Test func aPrintsEnlargedImageIsItsLargeImageTitledWithTheCardAndPrint() async throws {
        let model = model(try fixture.appModel())
        await model.open()
        let viewed = ViewedImage.print(try print(model, SearchModelFixture.emberNew), cardName: "Ember Spark")
        let url = try #require(viewed.url)
        #expect(url.path().contains("/large/"), "\(url)")
        #expect(viewed.title == "Ember Spark, TSB #7")
    }

    @Test func oracleTextKeepsInteriorBlankLinesAndDropsOuterOnes() {
        #expect(CardDetailModel.trimmedOracleText("\n \nFirst.\n\nSecond.\n\n") == "First.\n\nSecond.")
        #expect(CardDetailModel.trimmedOracleText("\n\n") == nil)
        #expect(CardDetailModel.trimmedOracleText(nil) == nil)
    }
}
