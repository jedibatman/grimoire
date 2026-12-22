// The first gameplay release (change improve-ios-card-detail, Decision 2): the earliest date
// among a card's released prints, leaving out special prints by the search's own rule.
import Foundation
import Testing
@testable import GrimoireData

struct FirstGameplayReleaseTests {
    private func firstRelease(_ id: UUID, today: String = "2026-12-17") async throws -> String? {
        let fixture = try SearchFixture()
        return try await CatalogSearch(catalog: fixture.catalog).firstGameplayRelease(oracleID: id, today: today)
    }

    /// Lissom Bolt's prints are from 2010, 2015, and 2099.
    @Test(arguments: ["2026-12-17", "2015-06-11", "2010-02-05"])
    func theEarliestReleasedPrintGivesTheDate(today: String) async throws {
        #expect(try await firstRelease(SearchFixture.lissomBolt, today: today) == "2010-02-05")
    }

    @Test func aPrintNotYetReleasedGivesNoDate() async throws {
        #expect(try await firstRelease(SearchFixture.lissomBolt, today: "2010-02-04") == nil)
    }

    /// Art series sets, a memorabilia set, an art series layout, and a blank token.
    @Test(arguments: [
        SearchFixture.galleryStudy, SearchFixture.keepsakeGolem, SearchFixture.sketchPhantom, SearchFixture.sparkToken,
    ])
    func aCardWithOnlySpecialPrintsHasNone(id: UUID) async throws {
        #expect(try await firstRelease(id) == nil, "\(SearchFixture.name(id))")
    }

    @Test func aCardWithASpecialPrintKeepsItsGameplayDate() async throws {
        #expect(try await firstRelease(SearchFixture.hollowIdol) == "2009-07-17")
    }

    @Test func aTokenWithItsOwnTextCounts() async throws {
        #expect(try await firstRelease(SearchFixture.gizmoWhelp) == "2016-01-15")
    }

    @Test func anUnknownCardHasNone() async throws {
        #expect(try await firstRelease(UUID()) == nil)
    }
}
