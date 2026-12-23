// The backup format's shared cases (change add-collection-backup-format's design, "Produced For
// Changes 3 And 4"), as the phone runs them.
import Foundation
import GrimoireData
import Testing
@testable import GrimoirePortability

struct BackupContract: FixtureContract, Sendable {
    static let folder = "collection-backup/v1"

    let now: Date
    let ownerMarker: UUID
    let otherOwnerMarker: UUID
    let cases: [BackupCase]

    var phoneCases: [BackupCase] { cases.filter(\.runsOnPhone) }

    func marker(_ account: ExpectedAccount) -> UUID? {
        switch account {
        case .unbound: nil
        case .owner: ownerMarker
        case .otherOwner: otherOwnerMarker
        }
    }

    static func load() throws -> BackupContract {
        let file = try ContractFixtures.object(
            ContractFixtures.object(ContractFixtures.data("\(folder)/cases.json")),
            requiring: ["fixtures", "version", "owner", "otherOwner", "now", "accountMarkers", "cases"], in: folder)
        let markers = try ContractFixtures.object(
            file["accountMarkers"], requiring: ["owner", "otherOwner"], in: "\(folder): accountMarkers")
        guard file["fixtures"] as? String == "grimoire-collection-backup-cases", file["version"] as? Int == 1,
              let now = (file["now"] as? String).flatMap(Timestamp.date(from:)),
              let owner = (markers["owner"] as? String).flatMap(UUID.init(uuidString:)),
              let otherOwner = (markers["otherOwner"] as? String).flatMap(UUID.init(uuidString:))
        else { throw FixtureError("\(folder): header") }
        return BackupContract(
            now: now, ownerMarker: owner, otherOwnerMarker: otherOwner,
            cases: try ContractFixtures.objects(file["cases"], in: folder).map(BackupCase.read))
    }

    /// The copies of a `states/` file, read without the package's own reader, which the cases test.
    static func copies(_ path: String) throws -> [Copy] {
        struct File: Decodable { let copies: [Row] }
        struct Row: Decodable {
            let id: UUID, game: String, name: String, set_code: String?, collector_number: String?, catalog_print_id: UUID?
            let finish: Finish, condition: Condition, notes: String?, inserted_at: String, updated_at: String
        }
        return try JSONDecoder().decode(File.self, from: ContractFixtures.data("\(folder)/\(path)")).copies.map { row in
            guard let insertedAt = Timestamp.date(from: row.inserted_at), let updatedAt = Timestamp.date(from: row.updated_at)
            else { throw FixtureError("\(path): \(row.id)") }
            return Copy(
                id: row.id, game: row.game, name: row.name, setCode: row.set_code, collectorNumber: row.collector_number,
                catalogPrintID: row.catalog_print_id, finish: row.finish, condition: row.condition, notes: row.notes,
                insertedAt: insertedAt, updatedAt: updatedAt)
        }
    }

    /// `file-too-large`: the minimal file, then spaces to 67,108,865 bytes. `too-many-copies`: its
    /// first line, 100,001 of its copy with ids ending in 1 to 100,001, and its last line.
    static func generate(_ rule: String) throws -> Data {
        let minimal = try ContractFixtures.data("\(folder)/valid/minimal.grimoirebackup")
        switch rule {
        case "file-too-large":
            return minimal + Data(repeating: 0x20, count: 67_108_865 - minimal.count)
        case "too-many-copies":
            let lines = String(decoding: minimal, as: UTF8.self).split(separator: "\n", omittingEmptySubsequences: false)
            let parts = lines.count == 4 ? lines[1].split(separator: "5c0a1b2c-3d4e-4f50-8a61-7b8c9d0e1f20") : []
            guard parts.count == 2 else { throw FixtureError("The minimal file is not three lines with the minimal copy") }
            var text = "\(lines[0])\n"
            for number in 1...100_001 {
                if number > 1 { text += ",\n" }
                let digits = String(number)
                text += parts[0] + "00000000-0000-4000-8000-" + String(repeating: "0", count: 12 - digits.count) + digits + parts[1]
            }
            return Data((text + "\n\(lines[2])\n").utf8)
        default:
            throw FixtureError("Unknown generate rule \(rule)")
        }
    }
}

/// The account the phone follows, as the cases name it.
enum ExpectedAccount: String, Decodable, Sendable { case unbound, owner, otherOwner }

struct ExpectedBackupRow: Decodable, Sendable, Equatable {
    let index: Int
    let action: String
    let restoredCopyId: String?
    let issues: [String]                      // codes, in issue order
    let details: [String: [String: String]]?   // by code, for the issues that have any
}

struct ExpectedBackupTotals: Decodable, Sendable, Equatable {
    let copiesRead, copiesToCreate, copiesToUpdate, copiesUnchanged, copiesKeptNewer, copiesSkipped, copiesToDelete: Int
}

/// `expect` with the members of `expect.ios` applied.
struct BackupExpectation: Decodable, Sendable {
    let complete: Bool
    let fileIssue: String?
    let fileIssueDetails: [String: String]?
    let rows: [ExpectedBackupRow]
    let totals: ExpectedBackupTotals
    let after: String?
    let otherOwnerAfter: String?
    let boundAfter: ExpectedAccount?
    let recordedFreshIds: Bool?

    var freshIds: Bool { recordedFreshIds ?? false }

    private enum CodingKeys: String, CodingKey {
        case complete, fileIssue, fileIssueDetails, rows, totals, after, otherOwnerAfter, boundAfter, recordedFreshIds = "freshIds"
    }
}

struct BackupCase: Sendable, CustomTestStringConvertible {
    let name: String
    let runsOnPhone: Bool
    let file: ContractFile
    let mode: String
    let before: String
    let otherOwnerBefore: String?
    let boundBefore: ExpectedAccount
    let expect: BackupExpectation

    /// The followed account after the apply; unchanged unless the case says otherwise.
    var boundAfter: ExpectedAccount { expect.boundAfter ?? boundBefore }

    var testDescription: String { name }

    static func read(_ value: [String: Any]) throws -> BackupCase {
        let name = value["name"] as? String ?? "a case without a name"
        let item = try ContractFixtures.object(
            value,
            requiring: ["name", "description", "platforms", "catalog", "file", "mode", "before", "otherOwnerBefore", "expect"],
            allowing: ["iosBoundBefore", "noAccountIds"], in: name)
        let merged = try ContractFixtures.applyingIOS(
            item["expect"],
            members: ["complete", "fileIssue", "fileIssueDetails", "rows", "totals", "after", "otherOwnerAfter"],
            optional: ["freshIds"], phoneOnly: ["boundAfter"], in: name)
        for row in try ContractFixtures.objects(merged["rows"], in: "\(name): rows") {
            try ContractFixtures.object(
                row, requiring: ["index", "action", "restoredCopyId", "issues"], allowing: ["details"], in: "\(name): row")
        }
        try ContractFixtures.object(
            merged["totals"],
            requiring: ["copiesRead", "copiesToCreate", "copiesToUpdate", "copiesUnchanged", "copiesKeptNewer", "copiesSkipped", "copiesToDelete"],
            in: "\(name): totals")
        if let bound = merged["boundAfter"], !(bound is String) { throw FixtureError("\(name): boundAfter") }
        let expect = try ContractFixtures.decode(BackupExpectation.self, from: merged)

        let runsOnPhone = try ContractFixtures.runsOnPhone(item, in: name)
        // The phone has one collection, no no-account choice, and always a catalog.
        if runsOnPhone {
            guard item["catalog"] as? String == "catalog.json", item["noAccountIds"] == nil, item["otherOwnerBefore"] is NSNull,
                  expect.otherOwnerAfter == nil
            else { throw FixtureError("\(name): a phone case holds what only the web runs") }
        }
        let boundBefore: ExpectedAccount
        if let token = item["iosBoundBefore"] {
            guard let account = (token as? String).flatMap(ExpectedAccount.init) else { throw FixtureError("\(name): iosBoundBefore") }
            boundBefore = account
        } else {
            boundBefore = .owner
        }
        guard let mode = item["mode"] as? String, let before = item["before"] as? String else {
            throw FixtureError("\(name): mode or before")
        }
        return BackupCase(
            name: name, runsOnPhone: runsOnPhone, file: try ContractFile(item["file"], in: name), mode: mode, before: before,
            otherOwnerBefore: item["otherOwnerBefore"] as? String, boundBefore: boundBefore, expect: expect)
    }
}

/// The collection a case leaves, compared as change 2's design says: copy by copy, every member,
/// by code point. Under `freshIDs`, a stored copy whose id is not in `after` compares without its
/// id, which must be a version 4 id that neither the file nor `before` has.
struct ExpectedCopies {
    let after: [Copy]
    var freshIDs = false
    var fileIDs: Set<UUID> = []
    var before: [Copy] = []

    /// What differs, one line each; empty when nothing does.
    func differences(from stored: [Copy]) -> [String] {
        let expected = Dictionary(after.map { ($0.id, $0) }) { first, _ in first }
        var found: [String] = []
        var unmatched = expected
        var fresh: [Copy] = []
        for copy in stored {
            if let match = expected[copy.id] {
                if unmatched.removeValue(forKey: copy.id) == nil { found.append("\(copy.id) is stored twice") }
                if Self.members(copy) != Self.members(match) { found.append("\(copy.id) is \(copy), not \(match)") }
            } else {
                fresh.append(copy)
            }
        }
        guard freshIDs else {
            return found + fresh.map { "\($0.id) is not expected" } + unmatched.keys.map { "\($0) is missing" }
        }
        let known = fileIDs.union(before.map(\.id))
        for copy in fresh where known.contains(copy.id) || copy.id.uuid.6 >> 4 != 4 || copy.id.uuid.8 >> 6 != 2 {
            found.append("\(copy.id) is not a fresh id")
        }
        if fresh.map(Self.membersWithoutID).sorted() != unmatched.values.map(Self.membersWithoutID).sorted() {
            found.append("The copies under fresh ids are \(fresh), not \(Array(unmatched.values))")
        }
        return found
    }

    /// A text that is equal only for copies whose eleven members are equal code point by code point.
    private static func members(_ copy: Copy) -> String { CollectionDigest.digest([copy]) }

    private static func membersWithoutID(_ copy: Copy) -> String {
        var copy = copy
        copy.id = UUID(uuid: UUID_NULL)
        return members(copy)
    }
}
