// Backup files written out member by member, so a test can give any member any JSON text.
import Foundation

enum BackupText {
    static let id = "5c0a1b2c-3d4e-4f50-8a61-7b8c9d0e1f20"

    /// A version 1 file of `copies`, each a JSON text. A change replaces or adds a member's JSON
    /// text, or, when nil, leaves the member out.
    static func file(_ changes: [String: String?] = [:], copies: [String] = [copy()]) -> Data {
        Data(object(
            [("format", #""grimoire-collection-backup""#), ("version", "1"), ("exported_at", #""2026-12-08T12:00:00Z""#),
             ("source", #""web""#), ("account", "null"), ("copies", "[\(copies.joined(separator: ","))]")],
            changes).utf8)
    }

    /// A valid copy with the changes.
    static func copy(_ changes: [String: String?] = [:]) -> String {
        object(
            [("id", #""\#(id)""#), ("game", #""mtg""#), ("name", #""Lightning Bolt""#), ("set_code", #""STA""#),
             ("collector_number", #""105""#), ("catalog_print_id", #""b14fae63-2e82-49c1-8e62-d84a65f27479""#),
             ("finish", #""foil""#), ("condition", #""near_mint""#), ("notes", "null"),
             ("inserted_at", #""2026-06-01T10:00:00Z""#), ("updated_at", #""2026-06-01T10:00:00Z""#)],
            changes)
    }

    /// A copy id ending in `number`.
    static func id(_ number: Int) -> String {
        "00000000-0000-4000-8000-" + String(repeating: "0", count: 12 - String(number).count) + String(number)
    }

    private static func object(_ members: [(name: String, value: String)], _ changes: [String: String?]) -> String {
        var texts: [String] = []
        for member in members {
            guard let value = changes[member.name, default: member.value] else { continue }
            texts.append(#""\#(member.name)":\#(value)"#)
        }
        for (name, value) in changes.sorted(by: { $0.key < $1.key }) where !members.contains(where: { $0.name == name }) {
            if let value { texts.append(#""\#(name)":\#(value)"#) }
        }
        return "{" + texts.joined(separator: ",") + "}"
    }
}
