// CollectionService.deleteGroup and deleteCopy (task 7.4; design, Decision 13, and
// `collection-management` "Whole-Group Deletion").
import Foundation
import GrimoireData
import Testing
@testable import GrimoireCollection

@Suite struct DeleteTests {
    let fixture: CollectionCatalogFixture
    let service: CollectionService

    init() throws {
        fixture = try CollectionCatalogFixture()
        service = fixture.service(clock: TestClock(), ids: TestIDs())
    }

    /// A three-copy group (1 to 3), a copy differing only in notes (4), and a manual copy (5).
    private func insertCollection() async throws {
        try await fixture.insert([
            makeCopy(copyID(1), inserted: 0),
            makeCopy(copyID(2), inserted: 1),
            makeCopy(copyID(3), inserted: 2),
            makeCopy(copyID(4), notes: "Binder 3"),
            makeCopy(copyID(5), game: "pokemon", name: "Pocket Critter", setCode: nil, collectorNumber: nil, print: nil),
        ])
    }

    @Test func aGroupDeleteThroughAnyCopyRemovesTheWholeGroup() async throws {
        try await insertCollection()
        #expect(try await service.deleteGroup(addressedCopyID: uuid(2)) == 3)
        #expect(try await fixture.rows().compactMap { $0["id"] } == [copyID(4), copyID(5)])
        #expect(try await service.deleteGroup(addressedCopyID: uuid(5)) == 1)
        #expect(try await fixture.rows().compactMap { $0["id"] } == [copyID(4)])
    }

    @Test func aGroupDeleteKeepsAGroupWhosePrintIsNotInThisCatalog() async throws {
        try await fixture.insert([
            makeCopy(copyID(1), name: "Lost Print", print: CollectionCatalogFixture.absent),
            makeCopy(copyID(2), name: "Lost Print", print: CollectionCatalogFixture.absent),
            makeCopy(copyID(3)),
        ])
        let service = fixture.service(clock: TestClock(), ids: TestIDs(), catalog: fixture.withoutCatalog)
        #expect(try await service.deleteGroup(addressedCopyID: uuid(3)) == 1)
        #expect(try await service.deleteGroup(addressedCopyID: uuid(1)) == 2)
        #expect(try await fixture.copyCount() == 0)
    }

    /// A delete confirmed for copies 1 to 3 deletes nothing once an import has changed them
    /// (change add-ios-collection-portability, Decision 18).
    @Test func aGroupThatIsNotTheOneShownIsNotDeleted() async throws {
        try await insertCollection()
        func expectRefused(_ shown: ShownCopies, sourceLocation: SourceLocation = #_sourceLocation) async throws {
            let before = try await fixture.rows()
            await #expect(throws: CollectionError.groupChanged, sourceLocation: sourceLocation) {
                try await service.deleteGroup(addressedCopyID: uuid(1), expecting: shown)
            }
            #expect(try await fixture.rows() == before, sourceLocation: sourceLocation)
        }
        let shown = ShownCopies(try #require(try await service.group(containing: uuid(1))))
        #expect(shown.copyIDs == [uuid(1), uuid(2), uuid(3)])

        try await fixture.insert([makeCopy(copyID(6))])                 // more
        try await expectRefused(shown)
        try await service.deleteCopy(copyID: uuid(3))                   // as many, but not the same
        try await expectRefused(shown)
        try await service.deleteCopy(copyID: uuid(6))                   // fewer
        try await expectRefused(shown)
        let remaining: Set = [uuid(1), uuid(2)]
        for printID in [nil, CollectionCatalogFixture.absent] {         // another print
            try await expectRefused(ShownCopies(copyIDs: remaining, catalogPrintID: printID))
        }

        let now = ShownCopies(copyIDs: remaining, catalogPrintID: CollectionCatalogFixture.allPrices)
        #expect(try await service.deleteGroup(addressedCopyID: uuid(1), expecting: now) == 2)
        let manual = ShownCopies(copyIDs: [uuid(5)], catalogPrintID: nil)
        #expect(try await service.deleteGroup(addressedCopyID: uuid(5), expecting: manual) == 1)
        #expect(try await fixture.rows().compactMap { $0["id"] } == [copyID(4)])
    }

    @Test func anAbsentIDIsNotFoundAndChangesNothing() async throws {
        try await insertCollection()
        let before = try await fixture.rows()
        await #expect(throws: CollectionError.notFound) { try await service.deleteGroup(addressedCopyID: uuid(9)) }
        await #expect(throws: CollectionError.notFound) { try await service.deleteCopy(copyID: uuid(9)) }
        #expect(try await fixture.rows() == before)
    }

    @Test func aCopyDeleteRemovesOneCopy() async throws {
        try await insertCollection()
        try await service.deleteCopy(copyID: uuid(2))
        #expect(try await fixture.rows().compactMap { $0["id"] } == [copyID(1), copyID(3), copyID(4), copyID(5)])
        let group = try #require(try await service.group(containing: uuid(1)))
        #expect(group.copies.map(\.id) == [uuid(1), uuid(3)])
        await #expect(throws: CollectionError.notFound) { try await service.deleteCopy(copyID: uuid(2)) }
    }
}
