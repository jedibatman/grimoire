// Planning a backup (change add-collection-backup-format's design, "Row Warnings" and "Row
// Actions"; this change's Decisions 7 and 16).
import Foundation
import GrimoireData
import Testing
@testable import GrimoirePortability

@Suite struct BackupPlannerTests {
    private static let now = Date(timeIntervalSince1970: 1_780_308_000)   // 2026-06-01T10:00:00Z
    private static let boltID = UUID(uuidString: "b14fae63-2e82-49c1-8e62-d84a65f27479")
    private static let marker = UUID(uuidString: "34c20e5a-40f3-57e0-a0e4-35661196b308")
    private static let otherMarker = UUID(uuidString: "3b1d2b13-2bd2-5ff1-a617-f0965d150e2c")

    private func id(_ number: Int) throws -> UUID { try #require(UUID(uuidString: BackupText.id(number))) }

    private func copy(_ number: Int = 1, print: UUID? = nil, changedAfter seconds: TimeInterval = -1_000) throws -> Copy {
        Copy(
            id: try id(number), name: "Lightning Bolt", setCode: "STA", collectorNumber: "105", catalogPrintID: print, finish: .foil,
            notes: nil, insertedAt: Self.now.addingTimeInterval(-1_000_000), updatedAt: Self.now.addingTimeInterval(seconds))
    }

    private func bolt(
        name: String = "Lightning Bolt", setCode: String = "STA", number: String = "105", finishes: [Finish] = [.nonfoil, .foil]
    ) throws -> PrintFacts {
        PrintFacts(
            id: try #require(Self.boltID), oracleID: try id(900), name: name, oracleName: name, faceNames: [], setCode: setCode,
            collectorNumber: number, finishes: finishes)
    }

    /// A read file of `copies`, and one more row with an error for each of `errors`.
    private func document(_ copies: [Copy], errors: [BackupRowError] = [], account: UUID? = marker) -> BackupDocument {
        var rows = copies.enumerated().map { BackupReadRow(index: $0, copyID: $1.id, copy: $1, error: nil) }
        for error in errors { rows.append(BackupReadRow(index: rows.count, copyID: nil, copy: nil, error: error)) }
        return BackupDocument(
            header: BackupHeader(version: 1, exportedAt: "2026-06-01T10:00:00Z", source: "web", account: account, copyCount: rows.count),
            fileIssue: nil, fileIssueDetails: [:], copiesRead: rows.count, rows: rows)
    }

    private func plan(
        _ document: BackupDocument, _ mode: BackupMode = .merge, bound: UUID? = marker, prints: [PrintFacts] = [],
        over current: [Copy] = [], now: Date = now
    ) -> BackupPlan {
        BackupPlanner.plan(
            document, mode: mode, boundAccount: bound, prints: Dictionary(uniqueKeysWithValues: prints.map { ($0.id, $0) }),
            current: current, now: now)
    }

    private func onlyRow(_ plan: BackupPlan) throws -> BackupPlannedRow {
        #expect(plan.rows.count == 1)
        return try #require(plan.rows.first)
    }

    private func warnings(_ row: BackupPlannedRow) -> [String] { row.warnings.map(\.warning.rawValue) }

    // Print links

    @Test(arguments: BackupMode.allCases)
    func anUnresolvedPrintIDIsKeptAndPlansUnchangedAgain(_ mode: BackupMode) throws {
        let unresolved = try id(77)
        var row = try copy(print: unresolved)
        row.name = "A Name Only The File Knows"
        row.setCode = "NEW"
        row.collectorNumber = "1a"
        let file = document([row])
        let first = plan(file, mode, prints: [try bolt()])
        let planned = try onlyRow(first)
        #expect(planned.action == .create)
        #expect(planned.warnings == [BackupRowIssue(warning: .printNotInCatalog, details: [:])])
        #expect(Copy.isSame(planned.written, row))
        #expect(planned.written?.catalogPrintID == unresolved)

        let again = try onlyRow(plan(file, mode, over: try first.applied(to: [])))
        #expect(again.action == .unchanged)
        #expect(again.written == nil)
        #expect(warnings(again) == ["print_not_in_catalog"])
    }

    @Test(arguments: BackupMode.allCases)
    func anUnresolvedPrintIDOverALinkedCopyRemovesNoLink(_ mode: BackupMode) throws {
        let stored = try copy(print: Self.boltID, changedAfter: -2_000)
        let row = try onlyRow(plan(document([try copy(print: try id(77))]), mode, prints: [try bolt()], over: [stored]))
        #expect(row.action == .update)
        #expect(row.written?.catalogPrintID == (try id(77)))
        #expect(warnings(row) == ["print_not_in_catalog"])
    }

    @Test(arguments: BackupMode.allCases)
    func aNullPrintOverALinkedCopyWarnsWithTheStoredPrint(_ mode: BackupMode) throws {
        let stored = try copy(print: Self.boltID, changedAfter: -2_000)
        let row = try onlyRow(plan(document([try copy()]), mode, over: [stored]))
        #expect(row.action == .update)
        #expect(row.written != nil)
        #expect(row.written?.catalogPrintID == nil)
        #expect(row.warnings == [BackupRowIssue(
            warning: .printLinkRemoved, details: ["storedPrintId": "b14fae63-2e82-49c1-8e62-d84a65f27479"])])
        // No stored link, no warning.
        #expect(try onlyRow(plan(document([try copy()]), mode, over: [try copy(changedAfter: -2_000)])).warnings.isEmpty)
    }

    @Test func aNullPrintThatIsNotWrittenRemovesNoLink() throws {
        let tie = try onlyRow(plan(document([try copy()]), over: [try copy(print: Self.boltID)]))
        #expect(tie.action == .unchanged)
        #expect(warnings(tie) == ["same_time_differs"])
        let newer = try onlyRow(plan(document([try copy()]), over: [try copy(print: Self.boltID, changedAfter: 0)]))
        #expect(newer.action == .keptNewer)
        #expect(newer.warnings.isEmpty)
    }

    @Test func aRowThatIsNotWrittenStillWarnsOfItsPrint() throws {
        let kept = try onlyRow(plan(document([try copy(print: try id(77))]), over: [try copy(changedAfter: 0)]))
        #expect(kept.action == .keptNewer)
        #expect(warnings(kept) == ["print_not_in_catalog"])
    }

    // The catalog's identity

    @Test func aResolvedPrintGivesItsIdentity() throws {
        var row = try copy(print: Self.boltID)
        #expect(try onlyRow(plan(document([row]), prints: [try bolt()])).warnings.isEmpty)
        row.name = "Bolt"
        row.collectorNumber = nil
        let planned = try onlyRow(plan(document([row]), prints: [try bolt()]))
        #expect(planned.warnings == [BackupRowIssue(warning: .identityFromCatalog, details: ["fields": "name,collector_number"])])
        #expect(Copy.isSame(planned.written, try copy(print: Self.boltID)))
        row.setCode = "OTHER"
        #expect(try onlyRow(plan(document([row]), prints: [try bolt()])).warnings.first?.details == ["fields": "name,set_code,collector_number"])
    }

    /// The bundled catalog stores set codes in lower case.
    @Test func aLowerCaseCatalogSetCodeIsNoDifference() throws {
        let planned = try onlyRow(plan(document([try copy(print: Self.boltID)]), prints: [try bolt(setCode: "sta")]))
        #expect(planned.warnings.isEmpty)
        #expect(planned.written?.setCode == "STA")
    }

    @Test func aCatalogNameInOtherCodePointsIsADifference() throws {
        var row = try copy(print: Self.boltID)
        row.name = "Se\u{301}ance"
        let planned = try onlyRow(plan(document([row]), prints: [try bolt(name: "S\u{E9}ance")]))
        #expect(planned.warnings == [BackupRowIssue(warning: .identityFromCatalog, details: ["fields": "name"])])
        #expect(PortabilityText.isSame(planned.written?.name, "S\u{E9}ance"))
    }

    @Test func aRowComparesAsItWouldBeWritten() throws {
        var row = try copy(print: Self.boltID)
        row.name = "Bolt"
        for mode in BackupMode.allCases {
            let planned = try onlyRow(plan(document([row]), mode, prints: [try bolt()], over: [try copy(print: Self.boltID)]))
            #expect(planned.action == .unchanged)
            #expect(warnings(planned) == ["identity_from_catalog"])
        }
    }

    @Test func aFinishThePrintLacksIsKept() throws {
        func planned(_ finish: Finish, of finishes: [Finish]) throws -> BackupPlannedRow {
            var row = try copy(print: Self.boltID)
            row.finish = finish
            return try onlyRow(plan(document([row]), prints: [try bolt(finishes: finishes)]))
        }
        #expect(warnings(try planned(.etched, of: [.nonfoil, .foil])) == ["finish_not_offered"])
        #expect(try planned(.etched, of: [.nonfoil, .foil]).written?.finish == .etched)
        #expect(try planned(.foil, of: [.nonfoil, .foil]).warnings.isEmpty)
        #expect(try planned(.etched, of: []).warnings.isEmpty)
        #expect(try planned(.unknown, of: [.nonfoil]).warnings.isEmpty)
    }

    /// `Copy` normalizes as it is encoded, so a plan must hold what the database will.
    @Test func aPlannedCopyIsStoredExactlyAsPlanned() async throws {
        var plain = try copy(2, print: try id(77))
        plain.name = "Se\u{301}ance"
        plain.setCode = "STSSI\u{130}"
        plain.notes = "a\nb"
        let spaced = try bolt(name: "\u{3000}Bolt ", setCode: "sta", number: " 105\n")
        let rows = plan(document([try copy(print: Self.boltID), plain]), prints: [spaced]).rows
        // The row's own text, "Lightning Bolt" of "STA", is compared with what will be stored.
        #expect(rows.first?.warnings == [BackupRowIssue(warning: .identityFromCatalog, details: ["fields": "name"])])
        #expect(rows.first?.written?.name == "Bolt")
        #expect(rows.first?.written?.setCode == "STA")
        let user = try UserDatabase.inMemory()
        for written in rows.compactMap(\.written) {
            let stored = try await user.writer.write { db in
                try written.insert(db)
                return try Copy.fetchOne(db, key: ["id": CopyID.text(written.id)])
            }
            #expect(Copy.isSame(stored, written))
        }
        #expect(rows.compactMap(\.written).count == 2)
    }

    // Merge and replace

    @Test func mergeKeepsTheLaterCopy() throws {
        let row = try copy()
        let older = try onlyRow(plan(document([row]), over: [try copy(changedAfter: -1_001)]))
        #expect(older.action == .update)
        #expect(older.restoredCopyID == row.id)
        #expect(Copy.isSame(older.written, row))
        let tie = try onlyRow(plan(document([row]), over: [row]))
        #expect(tie.action == .unchanged)
        #expect(tie.warnings.isEmpty)
        #expect(tie.written == nil)
        let newer = try onlyRow(plan(document([row]), over: [try copy(changedAfter: -999)]))
        #expect(newer.action == .keptNewer)
        #expect(newer.restoredCopyID == row.id)
        #expect(newer.warnings.isEmpty)
        #expect(newer.written == nil)
    }

    /// One change to each member but the id and `updated_at`; the last ones only respell a text.
    private func variants() throws -> [Copy] {
        let changes: [(inout Copy) -> Void] = [
            { $0.game = "other" }, { $0.name = "Bolt" }, { $0.setCode = nil }, { $0.collectorNumber = "106" },
            { $0.catalogPrintID = UUID() }, { $0.finish = .etched }, { $0.condition = .damaged }, { $0.notes = nil },
            { $0.insertedAt += 1 }, { $0.name = "Se\u{301}ance" }, { $0.setCode = "E\u{301}" }, { $0.collectorNumber = "e\u{301}" },
            { $0.notes = "e\u{301}" },
        ]
        return try changes.map { change in
            var copy = try respelled()
            change(&copy)
            return copy
        }
    }

    private func respelled() throws -> Copy {
        var copy = try copy()
        copy.name = "S\u{E9}ance"
        copy.setCode = "\u{C9}"
        copy.collectorNumber = "\u{E9}"
        copy.notes = "\u{E9}"
        return copy
    }

    @Test func aTieThatDiffersInAnyMemberWarnsAndKeepsTheStoredCopy() throws {
        for stored in try variants() {
            let row = try onlyRow(plan(document([try respelled()]), over: [stored]))
            #expect(row.action == .unchanged, "\(stored)")
            #expect(warnings(row) == ["same_time_differs"], "\(stored)")
            #expect(row.written == nil)
        }
        #expect(try onlyRow(plan(document([try respelled()]), over: [try respelled()])).warnings.isEmpty)
    }

    @Test func replaceUpdatesACopyThatDiffersInAnyMember() throws {
        var later = try respelled(), earlier = try respelled()
        later.updatedAt += 1
        earlier.updatedAt -= 1
        for stored in try variants() + [later, earlier] {
            let row = try onlyRow(plan(document([try respelled()]), .replace, over: [stored]))
            #expect(row.action == .update, "\(stored)")
            #expect(Copy.isSame(row.written, try respelled()))
            #expect(!warnings(row).contains("same_time_differs"))
        }
        #expect(try onlyRow(plan(document([try respelled()]), .replace, over: [try respelled()])).action == .unchanged)
    }

    @Test func replaceDeletesExactlyTheCopiesNoRowNamesInIDOrder() throws {
        let stored = try [9, 1, 30, 4, 2].map { try copy($0) }
        let file = document([try copy(4), try copy(5), try copy(1)])
        let replaced = plan(file, .replace, over: stored)
        #expect(replaced.complete)
        #expect(replaced.rows.map(\.action) == [.unchanged, .create, .unchanged])
        #expect(replaced.deletions == (try [2, 9, 30].map(id)))
        #expect(replaced.deletions == CopyID.ordered(replaced.deletions))
        #expect(replaced.totals == BackupTotals(
            copiesRead: 3, copiesToCreate: 1, copiesToUpdate: 0, copiesUnchanged: 2, copiesKeptNewer: 0, copiesSkipped: 0,
            copiesToDelete: 3))
        #expect(plan(file, .merge, over: stored).deletions.isEmpty)
        let emptied = plan(document([]), .replace, over: stored)
        #expect(emptied.complete)
        #expect(emptied.deletions == (try [1, 2, 4, 9, 30].map(id)))
    }

    @Test func aRowGivesItsCopyUnderTheIDToWrite() throws {
        let fresh = try id(500)
        func written(_ row: BackupPlannedRow) -> Copy? { row.copyToWrite { fresh } }
        let row = try copy(1)
        #expect(Copy.isSame(written(try onlyRow(plan(document([row])))), row))
        #expect(Copy.isSame(written(try onlyRow(plan(document([row]), over: [try copy(changedAfter: -2_000)]))), row))
        // Another account's row never goes in under the file's id.
        var underFreshID = row
        underFreshID.id = fresh
        #expect(Copy.isSame(written(try onlyRow(plan(document([row]), bound: Self.otherMarker, over: [row]))), underFreshID))
        #expect(written(try onlyRow(plan(document([row]), over: [row]))) == nil)
        #expect(written(try onlyRow(plan(document([row]), over: [try copy(changedAfter: 0)]))) == nil)
        #expect(written(try onlyRow(plan(document([], errors: [.invalidGame])))) == nil)
    }

    // Completeness

    @Test func aRowErrorBlocksReplaceAndOnlySkipsInMerge() throws {
        let file = document([try copy()], errors: [.invalidGame])
        let blocked = plan(file, .replace, over: [try copy(2)])
        #expect(!blocked.complete)
        #expect(blocked.fileIssue == .rowErrorsBlockReplace)
        #expect(blocked.deletions.isEmpty)
        #expect(blocked.rows.map(\.action) == [.create, .skipped])
        #expect(blocked.totals == BackupTotals(
            copiesRead: 2, copiesToCreate: 1, copiesToUpdate: 0, copiesUnchanged: 0, copiesKeptNewer: 0, copiesSkipped: 1,
            copiesToDelete: 0))
        let merged = plan(file)
        #expect(merged.complete)
        #expect(merged.fileIssue == nil)
        #expect(merged.rows.last == BackupPlannedRow(
            index: 1, copyID: nil, action: .skipped, restoredCopyID: nil, written: nil, error: .invalidGame, warnings: []))
    }

    @Test func aMergeWithNothingToImportIsIncomplete() {
        for file in [document([]), document([], errors: [.invalidCopy, .invalidID])] {
            let merged = plan(file)
            #expect(!merged.complete)
            #expect(merged.fileIssue == .noImportableCopies)
        }
    }

    @Test func aFileIssueStopsThePlan() throws {
        let shared = BackupReader.read(BackupText.file(copies: [BackupText.copy(), BackupText.copy()]))
        let stopped = plan(shared, .replace, over: [try copy(2)])
        #expect(!stopped.complete)
        #expect(stopped.fileIssue == .duplicateCopyID)
        #expect(stopped.fileIssueDetails == ["copyId": BackupText.id])
        #expect(stopped.header == shared.header)
        #expect(stopped.accountMatch == .noAccount)
        #expect(stopped.accountChange == .keeps)
        #expect(stopped.rows.isEmpty)
        #expect(stopped.deletions.isEmpty)
        #expect(stopped.totals == BackupTotals(
            copiesRead: 2, copiesToCreate: 0, copiesToUpdate: 0, copiesUnchanged: 0, copiesKeptNewer: 0, copiesSkipped: 0,
            copiesToDelete: 0))
        #expect(plan(BackupReader.read(Data())).accountMatch == nil)
    }

    // Warnings

    @Test func aCopyChangedMoreThanADayAheadWarns() throws {
        func planned(_ seconds: TimeInterval, now: Date = Self.now) throws -> [String] {
            warnings(try onlyRow(plan(document([try copy(changedAfter: seconds)]), now: now)))
        }
        #expect(try planned(86_400).isEmpty)
        #expect(try planned(86_401) == ["future_timestamp"])
        // A copy also added in the future warns as well.
        var added = try copy(changedAfter: 200_000)
        added.insertedAt = Self.now + 100_000
        #expect(warnings(try onlyRow(plan(document([added])))) == ["future_timestamp"])
        // The clock's fraction of a second counts.
        #expect(try planned(86_400, now: Self.now - 0.5) == ["future_timestamp"])
        #expect(try planned(86_401, now: Self.now + 1).isEmpty)
    }

    @Test func warningsComeInChangeTwosOrder() throws {
        #expect(BackupRowWarning.allCases.map(\.rawValue) == [
            "print_not_in_catalog", "identity_from_catalog", "finish_not_offered", "future_timestamp", "same_time_differs",
            "print_link_removed",
        ])
        let ahead: TimeInterval = 100_000
        var resolved = try copy(print: Self.boltID, changedAfter: ahead)
        resolved.name = "Bolt"
        resolved.finish = .etched
        var stored = try copy(print: Self.boltID, changedAfter: ahead)
        let tie = try onlyRow(plan(document([resolved]), prints: [try bolt()], over: [stored]))
        #expect(warnings(tie) == ["identity_from_catalog", "finish_not_offered", "future_timestamp", "same_time_differs"])
        let unresolved = try onlyRow(plan(document([try copy(print: try id(77), changedAfter: ahead)]), over: [stored]))
        #expect(warnings(unresolved) == ["print_not_in_catalog", "future_timestamp", "same_time_differs"])
        stored.updatedAt = Self.now
        let removed = try onlyRow(plan(document([try copy(changedAfter: ahead)]), over: [stored]))
        #expect(warnings(removed) == ["future_timestamp", "print_link_removed"])
    }

    // The followed account

    private enum Outcome: CaseIterable { case creates, updates, changesNothing, incomplete }

    private struct Pairing {
        let bound: UUID?, file: UUID?, match: BackupAccountMatch
        let afterMerge: BackupAccountChange     // of a merge that creates or updates a copy
        let afterReplace: BackupAccountChange
    }

    private static let pairings = [
        Pairing(bound: nil, file: nil, match: .noAccount, afterMerge: .keeps, afterReplace: .keeps),
        Pairing(bound: nil, file: marker, match: .same, afterMerge: .binds, afterReplace: .binds),
        Pairing(bound: marker, file: nil, match: .noAccount, afterMerge: .keeps, afterReplace: .unbinds),
        Pairing(bound: marker, file: marker, match: .same, afterMerge: .keeps, afterReplace: .keeps),
        Pairing(bound: otherMarker, file: marker, match: .other, afterMerge: .keeps, afterReplace: .moves),
    ]

    @Test func everyPairingOfMarkersHasItsMatchAndChange() throws {
        for pairing in Self.pairings {
            for mode in BackupMode.allCases {
                for outcome in Outcome.allCases {
                    let stored: [Copy] = switch outcome {
                    case .creates, .incomplete: []
                    case .updates: [try copy(changedAfter: -2_000)]
                    case .changesNothing: [try copy()]
                    }
                    // A merge is incomplete with no valid row, a replace with any error.
                    let file = outcome == .incomplete
                        ? document([], errors: [.invalidName], account: pairing.file) : document([try copy()], account: pairing.file)
                    let planned = plan(file, mode, bound: pairing.bound, over: stored)
                    let expected: BackupAccountChange = switch (mode, outcome) {
                    case (_, .incomplete), (.merge, .changesNothing): .keeps
                    case (.merge, _): pairing.afterMerge
                    case (.replace, _): pairing.afterReplace
                    }
                    let label = Comment(rawValue: "\(pairing) \(mode) \(outcome)")
                    #expect(planned.complete == (outcome != .incomplete), label)
                    #expect(planned.boundAccount == pairing.bound, label)
                    #expect(planned.accountMatch == pairing.match, label)
                    #expect(planned.accountChange == expected, label)
                    if outcome != .incomplete { #expect(planned.accountAfter == (expected == .keeps ? pairing.bound : pairing.file), label) }
                }
            }
        }
    }

    @Test func aMergeOfAnotherAccountsFileCreatesEveryRowUnderNoStoredID() throws {
        let stored = [
            try copy(1, print: Self.boltID, changedAfter: -2_000), try copy(2, print: Self.boltID), try copy(3, changedAfter: 0),
        ]
        let file = document([try copy(1), try copy(2), try copy(3), try copy(4)], errors: [.invalidGame])
        let merged = plan(file, bound: Self.otherMarker, over: stored)
        #expect(merged.complete)
        #expect(merged.rows.map(\.action) == [.create, .create, .create, .create, .skipped])
        #expect(merged.rows.allSatisfy { $0.restoredCopyID == nil && $0.warnings.isEmpty })
        // The row's id stays visible, and only as a placeholder in the copy.
        #expect(merged.rows.prefix(4).map(\.copyID) == (try [1, 2, 3, 4].map(id)))
        #expect(merged.rows.compactMap(\.written).count == 4)
        #expect(merged.deletions.isEmpty)
        let after = try merged.applied(to: stored)
        #expect(after.count == 7)
        for copy in stored { #expect(after.contains { $0.isSame(as: copy) }) }
        // The catalog's warnings and the clock's do not depend on a match.
        let warned = plan(document([try copy(1, print: try id(77), changedAfter: 90_000)]), bound: Self.otherMarker, over: stored)
        #expect(warnings(try onlyRow(warned)) == ["print_not_in_catalog", "future_timestamp"])
    }

    @Test func aReplaceWithAnotherAccountsFilePlansByID() throws {
        let stored = [try copy(1, print: Self.boltID, changedAfter: -2_000), try copy(2), try copy(3)]
        let replaced = plan(document([try copy(1), try copy(2), try copy(4)]), .replace, bound: Self.otherMarker, over: stored)
        #expect(replaced.accountMatch == .other)
        #expect(replaced.rows.map(\.action) == [.update, .unchanged, .create])
        #expect(replaced.rows.map(\.restoredCopyID) == (try [1, 2, 4].map(id)))
        #expect(warnings(try #require(replaced.rows.first)) == ["print_link_removed"])
        #expect(replaced.deletions == [try id(3)])
    }

    // Equality, which decides whether an apply is stale

    @Test func plansThatDifferOnlyInTheFollowedAccountAreNotEqual() throws {
        let file = document([try copy()], account: nil)
        let bound = plan(file, bound: Self.marker), other = plan(file, bound: Self.otherMarker)
        #expect(bound.rows == other.rows)
        #expect(bound.accountMatch == other.accountMatch)
        #expect(bound.accountChange == other.accountChange)
        #expect(bound != other)
        #expect(bound == plan(file, bound: Self.marker))
    }

    @Test func plansThatWriteOtherCodePointsAreNotEqual() throws {
        let copies = try variants(), original = try respelled()
        for changed in copies {
            #expect(plan(document([original])) != plan(document([changed])), "\(changed)")
        }
        #expect(plan(document([original])) == plan(document([try respelled()])))
        // The catalog respelling a print's name changes what the same file would write.
        let row = try copy(print: Self.boltID)
        #expect(plan(document([row]), prints: [try bolt(name: "S\u{E9}ance")])
            != plan(document([row]), prints: [try bolt(name: "Se\u{301}ance")]))
    }

    @Test func plannedRowsCompareEveryMember() throws {
        func row(
            index: Int = 0, copyID: UUID?, action: BackupRowAction = .create, restored: UUID? = nil, written: Copy? = nil,
            error: BackupRowError? = nil, warnings: [BackupRowIssue] = []
        ) -> BackupPlannedRow {
            BackupPlannedRow(
                index: index, copyID: copyID, action: action, restoredCopyID: restored, written: written, error: error, warnings: warnings)
        }
        let one = try id(1), base = row(copyID: one)
        #expect(base == row(copyID: one))
        for other in [
            row(index: 1, copyID: one), row(copyID: nil), row(copyID: one, action: .update), row(copyID: one, restored: one),
            row(copyID: one, written: try copy()), row(copyID: one, error: .invalidGame),
            row(copyID: one, warnings: [BackupRowIssue(warning: .futureTimestamp, details: [:])]),
        ] {
            #expect(base != other)
        }
    }

    // Scale

    @Test(.timeLimit(.minutes(5)))
    func theLargestFilePlansInLinearTime() throws {
        let copies = try (1...BackupFormat.maxCopies).map { try copy($0, print: $0.isMultiple(of: 2) ? Self.boltID : nil) }
        let file = document(copies)
        let half = Array(copies.suffix(50_000)) + (try (200_001...250_000).map { try copy($0) })
        let replaced = plan(file, .replace, prints: [try bolt()], over: half)
        #expect(replaced.totals == BackupTotals(
            copiesRead: 100_000, copiesToCreate: 50_000, copiesToUpdate: 0, copiesUnchanged: 50_000, copiesKeptNewer: 0,
            copiesSkipped: 0, copiesToDelete: 50_000))
        #expect(plan(file, prints: [try bolt()], over: half).totals.copiesToCreate == 50_000)
    }
}
