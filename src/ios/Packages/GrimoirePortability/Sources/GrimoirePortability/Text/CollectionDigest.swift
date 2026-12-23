// The digest that tells an import whether the collection changed since its preview (design,
// Decision 6), as the backup format defines it (change add-collection-backup-format's design,
// "Preview Fingerprint And Collection Digest").
import CryptoKit
import Foundation
import GrimoireData

public enum CollectionDigest {
    /// The lowercase SHA-256 hex of the compact JSON array `["grimoire-collection-digest-v1",
    /// [[id, game, name, set_code, collector_number, catalog_print_id, finish, condition, notes,
    /// inserted_at, updated_at], …]]` over the copies in id order, whatever order they come in.
    public static func digest(_ copies: [Copy]) -> String {
        var hash = SHA256()
        var bytes = Array(#"["grimoire-collection-digest-v1",["#.utf8)
        for (index, copy) in copies.sorted(by: { CopyID.precedes($0.id, $1.id) }).enumerated() {
            if index > 0 { bytes.append(UInt8(ascii: ",")) }
            append(copy, to: &bytes)
            hash.update(data: bytes)
            bytes.removeAll(keepingCapacity: true)
        }
        bytes.append(contentsOf: "]]".utf8)
        hash.update(data: bytes)
        return hash.finalize().map { ($0 < 16 ? "0" : "") + String($0, radix: 16) }.joined()
    }

    private static func append(_ copy: Copy, to bytes: inout [UInt8]) {
        let members: [String?] = [
            CopyID.text(copy.id), copy.game, copy.name, copy.setCode, copy.collectorNumber,
            copy.catalogPrintID.map(CopyID.text), copy.finish.rawValue, copy.condition.rawValue, copy.notes,
            Timestamp.string(from: copy.insertedAt), Timestamp.string(from: copy.updatedAt),
        ]
        for (index, member) in members.enumerated() {
            bytes.append(UInt8(ascii: index == 0 ? "[" : ","))
            if let member {
                JSONEscaping.append(member, to: &bytes)
            } else {
                bytes.append(contentsOf: "null".utf8)
            }
        }
        bytes.append(UInt8(ascii: "]"))
    }
}
