// The shared contract fixtures as the phone's runners read them: strictly, so that a case or a
// member nobody checks fails here instead of passing unseen.
import Foundation
import GrimoireData
import Testing
@testable import GrimoirePortability

@Suite struct ContractFixturesTests {
    // Files

    @Test func everyFileTheBackupCasesNameExists() throws {
        let contract = try BackupContract.load()
        for item in contract.cases {
            for path in [item.file.path, item.before, item.otherOwnerBefore, item.expect.after, item.expect.otherOwnerAfter] {
                guard let path else { continue }
                #expect(ContractFixtures.exists("\(BackupContract.folder)/\(path)"), "\(item.name): \(path)")
            }
        }
    }

    @Test func everyFileTheManaBoxCasesNameExists() throws {
        for item in try ManaBoxContract.load().cases {
            guard let path = item.file.path else { continue }
            #expect(ContractFixtures.exists("\(ManaBoxContract.folder)/\(path)"), "\(item.name): \(path)")
        }
    }

    @Test func everyPhoneStateFileIsNamedByACaseAndRead() throws {
        let contract = try BackupContract.load()
        let named = Set(contract.phoneCases.compactMap(\.expect.after).filter { $0.hasSuffix(".ios.grimoirebackup") })
        let states = ContractFixtures.root.appending(path: "\(BackupContract.folder)/states")
        let files = try FileManager.default.contentsOfDirectory(atPath: states.path())
            .filter { $0.hasSuffix(".ios.grimoirebackup") }.map { "states/\($0)" }
        #expect(named == Set(files))
        #expect(!named.isEmpty)
    }

    // Cases

    @Test func thePhoneRunsEveryCaseMarkedForIt() throws {
        let backup = try BackupContract.load()
        #expect(backup.cases.count == 76)
        #expect(backup.phoneCases.count == 70)
        #expect(Set(backup.cases.map(\.name)).count == backup.cases.count)
        let manaBox = try ManaBoxContract.load()
        #expect(manaBox.cases.count == 23)
        #expect(manaBox.phoneCases.count == 22)
        #expect(Set(manaBox.cases.map(\.name)).count == manaBox.cases.count)
    }

    @Test func theFollowedMarkerIsTheOwnersUnlessACaseSaysOtherwise() throws {
        let contract = try BackupContract.load()
        func markers(_ name: String) throws -> [UUID?] {
            let item = try #require(contract.cases.first { $0.name == name })
            return [contract.marker(item.boundBefore), contract.marker(item.boundAfter)]
        }
        let owner = UUID(uuidString: "34c20e5a-40f3-57e0-a0e4-35661196b308")
        let other = UUID(uuidString: "3b1d2b13-2bd2-5ff1-a617-f0965d150e2c")
        #expect(try markers("merge-into-empty") == [owner, owner])
        #expect(try markers("empty-replace") == [owner, nil])
        #expect(try markers("account-other-merge") == [owner, owner])
        #expect(try markers("account-other-replace") == [owner, other])
        #expect(try markers("ios-unbound-merge-binds") == [nil, other])
        #expect(try markers("ios-replace-no-account-unbinds") == [owner, nil])
    }

    // expect.ios

    private static let expect = #"""
        {"complete": true, "fileIssue": null, "fileIssueDetails": null, "rows": [], "after": "a", "otherOwnerAfter": null,
         "totals": {"copiesRead": 0, "copiesToCreate": 0, "copiesToUpdate": 0, "copiesUnchanged": 0, "copiesKeptNewer": 0,
                    "copiesSkipped": 0, "copiesToDelete": 0}
        """#

    private func backupCase(_ expect: String, members: String = "") throws -> BackupCase {
        try BackupCase.read(ContractFixtures.object(Data(#"""
            {"name": "n", "description": "d", "platforms": ["ios"], "catalog": "catalog.json", "file": "f", "mode": "merge",
             "before": "b", "otherOwnerBefore": null, \#(members) "expect": \#(expect)}
            """#.utf8)))
    }

    @Test func expectIOSReplacesOnlyTheMembersItNames() throws {
        let plain = try backupCase(Self.expect + "}")
        #expect(plain.expect.after == "a")
        #expect(plain.expect.boundAfter == nil)
        #expect(!plain.expect.freshIds)

        let after = try backupCase(Self.expect + #", "freshIds": true, "ios": {"after": "x"}}"#)
        #expect(after.expect.after == "x")
        #expect(after.expect.freshIds)
        #expect(after.expect.rows == plain.expect.rows)
        #expect(after.expect.totals == plain.expect.totals)
        #expect(after.expect.complete)

        let several = try backupCase(Self.expect + #"""
            , "ios": {"after": null, "complete": false, "boundAfter": "unbound",
                      "rows": [{"index": 0, "action": "create", "restoredCopyId": null, "issues": []}]}}
            """#)
        #expect(several.expect.after == nil)
        #expect(!several.expect.complete)
        #expect(several.expect.boundAfter == .unbound)
        #expect(several.expect.rows == [ExpectedBackupRow(index: 0, action: "create", restoredCopyId: nil, issues: [], details: nil)])
        #expect(several.expect.totals == plain.expect.totals)
    }

    @Test(arguments: [
        #", "extra": 1}"#,
        #", "boundAfter": "owner"}"#,
        #", "ios": {"extra": 1}}"#,
        #", "ios": {"boundAfter": "neither"}}"#,
        #", "ios": {"boundAfter": null}}"#,
        #", "ios": null}"#,
        #", "ios": {"rows": [{"index": 0, "action": "create", "restoredCopyId": null, "issues": [], "extra": 1}]}}"#,
        #", "ios": {"rows": [{"index": 0, "action": "create", "issues": []}]}}"#,
        #", "ios": {"totals": {"copiesRead": 0}}}"#,
        #", "ios": {"otherOwnerAfter": "states/empty.grimoirebackup"}}"#,
    ])
    func anExpectationTheRunnerWouldNotCheckIsRefused(_ rest: String) {
        #expect(throws: (any Error).self) { try backupCase(Self.expect + rest) }
    }

    @Test(arguments: [#""extra": 1,"#, #""noAccountIds": "new","#, #""iosBoundBefore": "x","#, #""iosBoundBefore": null,"#])
    func aCaseMemberTheRunnerWouldNotCheckIsRefused(_ members: String) {
        #expect(throws: (any Error).self) { try backupCase(Self.expect + "}", members: members) }
    }

    @Test func anExpectationMissingAMemberIsRefused() {
        #expect(throws: (any Error).self) {
            try backupCase(Self.expect.replacing(#""fileIssue": null, "#, with: "") + "}")
        }
    }

    @Test(arguments: [#"["iOS"]"#, "[]", #"["ios", "ios"]"#])
    func aPlatformNobodyRunsIsRefused(_ platforms: String) throws {
        #expect(throws: (any Error).self) { try ContractFixtures.runsOnPhone(["platforms": try list(platforms)], in: "n") }
    }

    private func list(_ text: String) throws -> Any { try JSONSerialization.jsonObject(with: Data(text.utf8)) }

    // Generated files

    @Test func theGeneratedBackupsFollowTheirRules() throws {
        let minimal = try ContractFixtures.data("\(BackupContract.folder)/valid/minimal.grimoirebackup")
        let large = try ContractFile.generated("file-too-large").data(in: BackupContract.self)
        #expect(large.count == 67_108_865)
        #expect(large.prefix(minimal.count) == minimal)
        #expect(large.suffix(3) == Data("   ".utf8))

        let many = try ContractFile.generated("too-many-copies").data(in: BackupContract.self)
        let lines = String(decoding: many, as: UTF8.self).split(separator: "\n", omittingEmptySubsequences: false)
        let minimalLines = String(decoding: minimal, as: UTF8.self).split(separator: "\n", omittingEmptySubsequences: false)
        #expect(lines.count == 100_004)   // the header, 100,001 copies, `]}`, and the end after its line feed
        #expect(lines.first == minimalLines.first)
        #expect(lines[1] == minimalLines[1].replacing("5c0a1b2c-3d4e-4f50-8a61-7b8c9d0e1f20", with: "00000000-0000-4000-8000-000000000001") + ",")
        #expect(lines[100_001].hasPrefix(#"{"id":"00000000-0000-4000-8000-000000100001","#))
        #expect(lines[100_001].hasSuffix("}"))
        #expect(lines.suffix(2) == ["]}", ""])
    }

    @Test func theGeneratedManaBoxFilesFollowTheirRules() throws {
        let large = try ContractFile.generated("file-too-large").data(in: ManaBoxContract.self)
        #expect(large.count == 2_097_153)
        let many = try ContractFile.generated("too-many-rows").data(in: ManaBoxContract.self)
        let lines = String(decoding: many, as: UTF8.self).split(separator: "\n")
        #expect(lines.count == 10_002)
        #expect(Set(lines.dropFirst()).count == 1)
    }

    @Test func anUnknownGenerateRuleIsRefused() {
        #expect(throws: (any Error).self) { try ContractFile.generated("other").data(in: BackupContract.self) }
        #expect(throws: (any Error).self) { try ContractFile.generated("other").data(in: ManaBoxContract.self) }
    }

    // Collections after a case

    private func copy(_ id: String, notes: String? = nil) throws -> Copy {
        let time = Date(timeIntervalSince1970: 1_780_308_000)
        return Copy(
            id: try #require(UUID(uuidString: id)), name: "Bolt", setCode: nil, collectorNumber: nil, catalogPrintID: nil,
            finish: .foil, notes: notes, insertedAt: time, updatedAt: time)
    }

    @Test func copiesCompareByIDAndEveryMember() throws {
        let one = try copy("00000000-0000-4000-8000-000000000001", notes: "\u{E9}")
        let two = try copy("00000000-0000-4000-8000-000000000002")
        #expect(ExpectedCopies(after: [one, two]).differences(from: [two, one]).isEmpty)
        #expect(!ExpectedCopies(after: [one, two]).differences(from: [one]).isEmpty)
        #expect(!ExpectedCopies(after: [one]).differences(from: [one, two]).isEmpty)
        let decomposed = try copy("00000000-0000-4000-8000-000000000001", notes: "e\u{301}")
        #expect(!ExpectedCopies(after: [one]).differences(from: [decomposed]).isEmpty)
    }

    @Test func copiesUnderFreshIDsCompareWithoutThem() throws {
        let kept = try copy("00000000-0000-4000-8000-000000000001", notes: "kept")
        let placeholder = try copy("00000000-0000-4000-8000-0000000000f1", notes: "new")
        let fileID = try #require(UUID(uuidString: "00000000-0000-4000-8000-000000000002"))
        let expected = ExpectedCopies(after: [kept, placeholder], freshIDs: true, fileIDs: [fileID], before: [kept])
        let fresh = try copy("a0000000-0000-4000-8000-000000000009", notes: "new")
        #expect(expected.differences(from: [kept, fresh]).isEmpty)

        var other = fresh
        other.notes = "other"
        #expect(!expected.differences(from: [kept, other]).isEmpty)
        #expect(!expected.differences(from: [kept, fresh, fresh]).isEmpty)
        #expect(!expected.differences(from: [fresh]).isEmpty)
        #expect(!expected.differences(from: [kept]).isEmpty)
        other = fresh
        other.id = fileID
        #expect(!expected.differences(from: [kept, other]).isEmpty)
        other.id = try #require(UUID(uuidString: "a0000000-0000-5000-8000-000000000009"))
        #expect(!expected.differences(from: [kept, other]).isEmpty)
        var changed = kept
        changed.notes = "changed"
        #expect(!expected.differences(from: [changed, fresh]).isEmpty)
    }

    // The print catalog

    @Test(arguments: [BackupContract.folder, ManaBoxContract.folder])
    func theFixtureCatalogAnswersBothReadPathsAlike(_ folder: String) async throws {
        let catalog = try FixturePrintCatalog(folder: folder)
        let ids = Set(catalog.facts.keys)
        #expect(!ids.isEmpty)
        #expect(try await catalog.prints(ids: ids) == catalog.facts)
        #expect(try await catalog.basePrints(ids: ids) == catalog.facts)
        let bolt = try #require(UUID(uuidString: "b14fae63-2e82-49c1-8e62-d84a65f27479"))
        let absent = try #require(UUID(uuidString: "b14fae63-2e82-49c1-8e62-d84a65f27470"))
        let found = try await catalog.prints(ids: [bolt, absent])
        #expect(found.keys.sorted { $0.uuidString < $1.uuidString } == [bolt])
        #expect(found[bolt] == PrintFacts(
            id: bolt, oracleID: try #require(UUID(uuidString: "4457ed35-7c10-48c8-9776-456485fdf070")), name: "Lightning Bolt",
            oracleName: "Lightning Bolt", faceNames: [], setCode: "STA", collectorNumber: "105", finishes: [.nonfoil, .foil, .etched]))
        #expect(try await catalog.prints(setCodes: ["sta"]).contains { $0.id == bolt })
        #expect(try await catalog.prints(setCodes: ["none"]).isEmpty)
        let overlaid = try await UserDatabase.inMemory().writer.read { db in
            try catalog.applyingOverlay(to: found, in: db)
        }
        #expect(overlaid == found)
    }

    @Test func printFactsCompareEveryTextByCodePoint() {
        func facts(name: String = "\u{E9}", oracle: String = "\u{E9}", faces: [String] = ["\u{E9}"], set: String = "\u{C9}", number: String = "\u{E9}")
            -> PrintFacts {
            PrintFacts(
                id: UUID(uuid: UUID_NULL), oracleID: UUID(uuid: UUID_NULL), name: name, oracleName: oracle, faceNames: faces, setCode: set,
                collectorNumber: number, finishes: [])
        }
        #expect(facts() == facts())
        let respelled = "e\u{301}"
        for other in [
            facts(name: respelled), facts(oracle: respelled), facts(faces: [respelled]), facts(faces: ["\u{E9}", "\u{E9}"]), facts(faces: []),
            facts(set: "E\u{301}"), facts(number: respelled),
        ] {
            #expect(facts() != other)
        }
    }
}
