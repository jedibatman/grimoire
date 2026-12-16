// Settings' catalog refresh section (change add-ios-catalog-and-collection, Decision 8, and the
// whole-change review's fix B1): Refresh Now turns on when a collection print is due, including
// one added since the refresher last looked at the collection, whether it was added before the
// section opened or while it is shown.
import Foundation
import GrimoireCollection
import GrimoireData
import Testing

@testable import Grimoire

@MainActor
struct CatalogRefreshModelTests {
    /// An AppModel over the bundled catalog and an empty in-memory collection, offline.
    private func appModel() async throws -> (AppModel, CatalogStore, ScratchFolder) {
        let folder = try ScratchFolder()
        let catalog = try Fixture.catalog(in: folder, catalogSHA256: Fixture.changedHash)
        let database = try UserDatabase.inMemory()
        let model = try Fixture.appModel(catalog: { catalog }, userDatabase: { database }, eventLog: { try Fixture.eventLog() })
        return (model, catalog, folder)
    }

    @Test func aPrintAddedBeforeTheSectionOpensTurnsRefreshNowOn() async throws {
        let (app, catalog, _) = try await appModel()
        let refresher = try #require(app.refresher)
        let collection = try #require(app.collection)
        #expect(await refresher.status == .neverRefreshed)
        _ = try await collection.add(AddCopiesRequest(identity: .print(try await Fixture.knownPrint(catalog).id), source: .search))

        let model = CatalogRefreshModel(refresher: refresher, collection: collection)
        let following = Task { await model.followStatus() }
        defer { following.cancel() }
        try await waitUntil { model.display?.refreshNowEnabled == true }
        #expect(model.display?.refreshNowEnabled == true)
    }

    @Test func aPrintAddedWhileTheSectionIsShownTurnsRefreshNowOn() async throws {
        let (app, catalog, _) = try await appModel()
        let refresher = try #require(app.refresher)
        let collection = try #require(app.collection)
        let model = CatalogRefreshModel(refresher: refresher, collection: collection)
        let following = Task { await model.followStatus() }
        let watching = Task { await model.followCollection() }
        defer {
            following.cancel()
            watching.cancel()
        }
        try await waitUntil { model.status != nil }
        #expect(model.display?.refreshNowEnabled == false)

        _ = try await collection.add(AddCopiesRequest(identity: .print(try await Fixture.knownPrint(catalog).id), source: .search))
        try await waitUntil { model.display?.refreshNowEnabled == true }
        #expect(model.display?.refreshNowEnabled == true)
    }
}
