// Copy ids as the backup format writes and orders them (design, Decision 2): lowercase
// hyphenated text in ordinal order.
import Foundation
import Testing
@testable import GrimoirePortability

@Suite struct CopyIDTests {
    @Test func theTextIsLowercase() throws {
        let id = try #require(UUID(uuidString: "5C0A1B2C-3D4E-4F50-8A61-7B8C9D0E1F20"))
        #expect(id.uuidString == "5C0A1B2C-3D4E-4F50-8A61-7B8C9D0E1F20")
        #expect(CopyID.text(id) == "5c0a1b2c-3d4e-4f50-8a61-7b8c9d0e1f20")
        #expect(CopyID.text(UUID(uuid: (0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0))) == "00000000-0000-0000-0000-000000000000")
    }

    @Test func theTextReadsBackAsTheSameID() {
        for _ in 0..<500 {
            let id = UUID()
            #expect(UUID(uuidString: CopyID.text(id)) == id)
        }
    }

    @Test func orderedSortsByTheLowercaseText() throws {
        // Digits sort before letters, and each group's difference counts.
        let sorted = [
            "0a000000-0000-4000-8000-000000000000", "0a000000-0000-4000-8000-00000000000a",
            "0a000000-0000-4000-8001-000000000000", "0a000000-0000-4001-8000-000000000000",
            "0a000000-0001-4000-8000-000000000000", "90000000-0000-4000-8000-000000000000",
            "a0000000-0000-4000-8000-000000000000", "f0000000-0000-4000-8000-000000000000",
        ]
        let ids = try sorted.map { try #require(UUID(uuidString: $0)) }
        #expect(CopyID.ordered(ids.reversed()).map(CopyID.text) == sorted)
        #expect(CopyID.ordered([UUID]()).isEmpty)
    }

    @Test func orderedAgreesWithTheTextForAnyIDs() {
        let ids = (0..<2_000).map { _ in UUID() }
        let byText = ids.map(CopyID.text).sorted { $0.utf8.lexicographicallyPrecedes($1.utf8) }
        #expect(CopyID.ordered(ids).map(CopyID.text) == byText)
    }
}
