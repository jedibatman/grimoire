// Concurrent changes (task 7.7; design, Decision 13, and `collection-management` "Serialized
// Group Mutation"), against a user database file in WAL mode, as the app opens it.
import Foundation
import GrimoireData
import Testing
@testable import GrimoireCollection

@Suite struct ConcurrencyTests {
    typealias Fixture = CollectionCatalogFixture

    let fixture: CollectionCatalogFixture
    let user: UserDatabase
    let service: CollectionService

    init() throws {
        fixture = try CollectionCatalogFixture()
        user = try UserDatabase(url: fixture.folder.url.appending(path: "user.sqlite"))
        service = CollectionService(user: user, catalog: EffectiveCatalog(catalog: fixture.catalog, user: user))
    }

    private func copyCount() async throws -> Int {
        try await user.writer.read { db in try Int.fetchOne(db, sql: "SELECT count(*) FROM copies") ?? 0 }
    }

    @Test func fiftyConcurrentSingleCopyAddsOfOneIdentityAddFiftyCopies() async throws {
        let service = service
        let first = try await service.add(AddCopiesRequest(identity: .print(Fixture.allPrices), count: 3, source: .search))
        let source = first.addedCopyIDs[0]
        let ids = try await withThrowingTaskGroup(of: [UUID].self) { group in
            for n in 0..<50 {
                let identity: CopyIdentity = n.isMultiple(of: 2) ? .print(Fixture.allPrices) : .sameAs(copyID: source)
                group.addTask {
                    try await service.add(AddCopiesRequest(identity: identity, source: .quickAdd)).addedCopyIDs
                }
            }
            return try await group.reduce(into: []) { $0 += $1 }
        }
        #expect(Set(ids).count == 50)
        #expect(try await copyCount() == 53)
        #expect(try await service.group(containing: source)?.copyCount == 53)
        #expect(try await service.printCount(printID: Fixture.allPrices) == 53)
    }

    @Test func anUpdateRacingADeleteOfOneGroupLeavesNoOrphan() async throws {
        let service = service
        for round in 0..<25 {
            let added = try await service.add(AddCopiesRequest(
                identity: .print(Fixture.allPrices), notes: "round \(round)", count: 3, source: .search))
            let addressed = added.addedCopyIDs[1]
            async let update: Result<CollectionGroup, CollectionError> = {
                do {
                    return .success(try await service.updateGroup(
                        addressedCopyID: addressed, GroupChanges(condition: .mint, notes: "moved", copies: 5)))
                } catch let error as CollectionError {
                    return .failure(error)
                }
            }()
            async let delete: Result<Int, CollectionError> = {
                do {
                    return .success(try await service.deleteGroup(addressedCopyID: addressed))
                } catch let error as CollectionError {
                    return .failure(error)
                }
            }()
            let (updated, deleted) = try await (update, delete)
            switch (updated, deleted) {
            case (.success(let group), .success(let removed)):
                // The update committed first, and the delete removed the whole updated group.
                #expect(group.copyCount == 5)
                #expect(removed == 5)
            case (.failure(let error), .success(let removed)):
                // The delete committed first; the update found no copy.
                #expect(error == .notFound)
                #expect(removed == 3)
            default:
                Issue.record("round \(round): update \(updated), delete \(deleted)")
            }
            #expect(try await copyCount() == 0, "round \(round)")
        }
    }
}
