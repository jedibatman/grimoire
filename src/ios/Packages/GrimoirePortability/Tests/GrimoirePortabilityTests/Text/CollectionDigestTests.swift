// The collection digest (change add-collection-backup-format's design, "Preview Fingerprint And
// Collection Digest"): the SHA-256 of one canonical JSON text, written out here by hand.
import CryptoKit
import Foundation
import GrimoireData
import Testing
@testable import GrimoirePortability

@Suite struct CollectionDigestTests {
    private func sha256(_ text: String) -> String {
        SHA256.hash(data: Data(text.utf8)).map { String(format: "%02x", $0) }.joined()
    }

    /// The copy of `collection-backup/v1/valid/minimal.grimoirebackup`.
    private func minimalCopy() throws -> Copy {
        let time = Date(timeIntervalSince1970: 1_780_308_000)
        return Copy(
            id: try #require(UUID(uuidString: "5c0a1b2c-3d4e-4f50-8a61-7b8c9d0e1f20")), name: "Lightning Bolt", setCode: "STA",
            collectorNumber: "105", catalogPrintID: UUID(uuidString: "b14fae63-2e82-49c1-8e62-d84a65f27479"),
            finish: .foil, condition: .nearMint, notes: nil, insertedAt: time, updatedAt: time)
    }

    private static let minimalRow = #"["5c0a1b2c-3d4e-4f50-8a61-7b8c9d0e1f20","mtg","Lightning Bolt","STA","105","#
        + #""b14fae63-2e82-49c1-8e62-d84a65f27479","foil","near_mint",null,"2026-06-01T10:00:00Z","2026-06-01T10:00:00Z"]"#

    @Test func theDigestOfNoCopiesIsTheEmptyArray() {
        #expect(CollectionDigest.digest([]) == sha256(#"["grimoire-collection-digest-v1",[]]"#))
    }

    @Test func theDigestOfTheMinimalCopyIsItsCanonicalText() throws {
        #expect(CollectionDigest.digest([try minimalCopy()])
            == sha256(#"["grimoire-collection-digest-v1",["# + Self.minimalRow + "]]"))
    }

    @Test func copiesAreWrittenInIDOrderWithNullsAndEscapes() throws {
        var other = try minimalCopy()
        other.id = try #require(UUID(uuidString: "0a000000-0000-4000-8000-000000000000"))
        other.game = "other"
        other.name = "Bolt \u{E9} \"\\/<\u{1}\t\u{7F}\u{A0}\u{2028}\u{1F600}"
        other.setCode = nil
        other.collectorNumber = nil
        other.catalogPrintID = nil
        other.notes = "a\nnote"
        let row = #"["0a000000-0000-4000-8000-000000000000","other","#
            + #""Bolt é \"\\/<\u0001\t\u007F\u00A0\u2028\uD83D\uDE00",null,null,null,"foil","near_mint","a\nnote","#
            + #""2026-06-01T10:00:00Z","2026-06-01T10:00:00Z"]"#
        let expected = sha256(#"["grimoire-collection-digest-v1",["# + row + "," + Self.minimalRow + "]]")
        #expect(CollectionDigest.digest([try minimalCopy(), other]) == expected)
        #expect(CollectionDigest.digest([other, try minimalCopy()]) == expected)
    }

    @Test(arguments: [
        "id", "game", "name", "setCode", "collectorNumber", "catalogPrintID", "finish", "condition", "notes",
        "insertedAt", "updatedAt",
    ])
    func theDigestChangesWithEachMember(_ member: String) throws {
        let copy = try minimalCopy()
        var changed = copy
        switch member {
        case "id": changed.id = UUID()
        case "game": changed.game = "other"
        case "name": changed.name = "Lightning Bolt "
        case "setCode": changed.setCode = nil
        case "collectorNumber": changed.collectorNumber = "106"
        case "catalogPrintID": changed.catalogPrintID = nil
        case "finish": changed.finish = .etched
        case "condition": changed.condition = .damaged
        case "notes": changed.notes = ""
        case "insertedAt": changed.insertedAt = copy.insertedAt.addingTimeInterval(-1)
        case "updatedAt": changed.updatedAt = copy.updatedAt.addingTimeInterval(1)
        default: Issue.record("Unknown member \(member)")
        }
        #expect(CollectionDigest.digest([copy]) != CollectionDigest.digest([changed]))
    }

    @Test func canonicallyEquivalentNamesHaveDifferentDigests() throws {
        var composed = try minimalCopy()
        composed.name = "\u{E9}"
        var decomposed = composed
        decomposed.name = "e\u{301}"
        #expect(CollectionDigest.digest([composed]) != CollectionDigest.digest([decomposed]))
    }
}
