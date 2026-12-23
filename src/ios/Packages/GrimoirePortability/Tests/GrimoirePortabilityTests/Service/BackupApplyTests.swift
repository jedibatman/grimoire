// Previews and applies of a backup on a user database in a file (design, Decisions 6, 7, and 16).
import Foundation
import GRDB
import GrimoireData
import Testing
@testable import GrimoirePortability

@Suite(.timeLimit(.minutes(5))) struct BackupApplyTests {
    private typealias Phone = TestPhone
    private static let marker = TestPhone.marker, otherMarker = TestPhone.otherMarker
    private static let bolt = UUID(uuidString: "b14fae63-2e82-49c1-8e62-d84a65f27479")!

    // The shared cases

    @Test func everyPhoneCaseLeavesItsExpectedCollectionAndAccount() async throws {
        let contract = try BackupContract.load()
        var ran = 0
        for item in contract.phoneCases {
            do {
                try await TemporaryFolder.use { try await check(item, of: contract, in: $0) }
            } catch {
                Issue.record(error, "\(item.name)")
            }
            ran += 1
        }
        #expect(ran == 70)
    }

    private func check(_ item: BackupCase, of contract: BackupContract, in folder: URL) async throws {
        let expect = item.expect, name = Comment(rawValue: item.name), now = contract.now
        let mode = try #require(BackupMode(rawValue: item.mode), name)
        let phone = try Phone(folder, now: { now })
        let before = try BackupContract.copies(item.before)
        try phone.store(before, following: contract.marker(item.boundBefore))
        let contents = try phone.contents()
        let file = try item.file.data(in: BackupContract.self)

        let preview = try await phone.preview(file, mode)
        BackupCasesTests.check(preview.plan, item, of: contract)
        #expect(preview.collectionDigest == CollectionDigest.digest(before), name)
        #expect(preview.previewedAt == now, name)
        #expect(try phone.contents() == contents, name)

        let outcome = try await phone.service.applyBackup(file, preview: preview, progress: nil)
        guard let after = expect.after else {
            #expect(outcome == .incomplete(preview), name)
            #expect(try phone.contents() == contents, name)
            #expect(phone.safetyBackupNames().isEmpty, name)
            return
        }
        guard case .applied(let applied) = outcome else {
            Issue.record("\(item.name): \(outcome)")
            return
        }
        let expected = ExpectedCopies(
            after: try BackupContract.copies(after), freshIDs: expect.freshIds, fileIDs: Set(preview.plan.rows.compactMap(\.copyID)),
            before: before)
        #expect(expected.differences(from: try phone.copies()) == [], name)
        #expect(try phone.marker() == contract.marker(item.boundAfter).map(CopyID.text), name)
        #expect(applied.counts == preview.plan.totals.counts, name)
    }

    // A change since the preview

    enum Change: CaseIterable { case namedCopy, otherCopy, overlay, account, noAccount }

    /// Changes one thing that the plan of `staleFile` was made from.
    private static func make(_ change: Change, _ db: Database) throws {
        switch change {
        case .namedCopy: try db.execute(sql: "UPDATE copies SET notes = 'edited' WHERE id = ?", arguments: [BackupText.id(1)])
        case .otherCopy: try db.execute(sql: "UPDATE copies SET notes = 'edited' WHERE id = ?", arguments: [BackupText.id(9)])
        case .overlay: try refresh(bolt, finishes: [.nonfoil], in: db)
        case .account: try FollowedAccount.write(otherMarker, in: db)
        case .noAccount: try FollowedAccount.write(nil, in: db)
        }
    }

    /// Copy 1 changes and copy 2 is new; the phone also holds copy 9.
    private static let staleFile = Phone.file([Phone.copy(1, print: bolt, notes: "new", minutes: 5), Phone.copy(2, print: bolt)], account: marker)

    private static func stalePhone(_ folder: URL, _ spy: (EffectivePrintCatalog) -> any PrintCatalog = { $0 }) throws -> Phone {
        // The overlay has to be the phone's own, so the catalog is made over the same database file.
        let user = try UserDatabase(url: folder.appending(path: "user.sqlite"))
        let store = try TemporaryCatalog(FixturePrintCatalog(folder: BackupContract.folder).facts.values, in: folder).store
        let phone = try Phone(folder, catalog: spy(EffectivePrintCatalog(EffectiveCatalog(catalog: store, user: user))))
        try phone.store([Phone.copy(1, print: bolt), Phone.copy(9)], following: marker)
        return phone
    }

    @Test(arguments: Change.allCases, BackupMode.allCases)
    func aChangeSinceThePreviewWritesNothingAndAnswersAFreshPreview(_ change: Change, _ mode: BackupMode) async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.stalePhone(folder)
            let preview = try await phone.preview(Self.staleFile, mode)
            #expect(preview.plan.complete)
            try await phone.user.writer.write { try Self.make(change, $0) }
            let contents = try phone.contents()

            let outcome = try await phone.service.applyBackup(Self.staleFile, preview: preview, progress: nil)
            let fresh = try await phone.preview(Self.staleFile, mode)
            #expect(outcome == .stale(fresh))
            #expect(try phone.contents() == contents)
            #expect(phone.safetyBackupNames().isEmpty)
            // Each change shows in the digest, in the plan, or in both.
            #expect((fresh.collectionDigest != preview.collectionDigest) == (change == .namedCopy || change == .otherCopy))
            #expect((fresh.plan != preview.plan) == (change != .namedCopy && change != .otherCopy))

            guard case .applied = try await phone.service.applyBackup(Self.staleFile, preview: fresh, progress: nil) else {
                Issue.record("The fresh preview was not applied")
                return
            }
        }
    }

    /// The catalog alone is read before the transaction. What changes after that is still seen.
    @Test(arguments: Change.allCases)
    func theCopiesTheAccountAndTheOverlayAreReadUnderTheWriteLock(_ change: Change) async throws {
        try await TemporaryFolder.use { folder in
            let user = try UserDatabase(url: folder.appending(path: "user.sqlite"))
            let spies = Recorder<SpyPrintCatalog>()
            let phone = try Self.stalePhone(folder) { catalog in
                let spy = SpyPrintCatalog(catalog: catalog, afterBasePrints: { try user.writer.write { try Self.make(change, $0) } })
                spies.append(spy)
                return spy
            }
            let preview = try await phone.preview(Self.staleFile, .replace)
            let outcome = try await phone.service.applyBackup(Self.staleFile, preview: preview, progress: nil)
            guard case .stale = outcome else {
                Issue.record("\(outcome)")
                return
            }
            #expect(try phone.copies().map(\.id) == [Phone.id(1), Phone.id(9)])
            #expect(try #require(spies.values.first).calls.values
                == [.prints([Self.bolt]), .basePrints([Self.bolt]), .applyingOverlay(isWriting: true)])
        }
    }

    @Test func anotherFileThanThePreviewedOneIsStale() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            try phone.store([Phone.copy(1), Phone.copy(2)], following: nil)
            let contents = try phone.contents()
            let preview = try await phone.preview(Phone.file([Phone.copy(1), Phone.copy(2)], account: nil), .replace)
            let other = Phone.file([Phone.copy(1)], account: nil)
            #expect(try await phone.service.applyBackup(other, preview: preview, progress: nil) == .stale(phone.preview(other, .replace)))
            #expect(try phone.contents() == contents)
        }
    }

    /// The clock moves on, but `future_timestamp` keeps the preview's reading.
    @Test func theApplyPlansWithThePreviewsClock() async throws {
        try await TemporaryFolder.use { folder in
            let days = Recorder<Int>()
            let phone = try Phone(folder, now: { Phone.now.addingTimeInterval(Double(days.values.count) * 400 * 86_400) })
            var future = Phone.copy(1)
            future.updatedAt = Timestamp.wholeSeconds(Phone.now.addingTimeInterval(30 * 86_400))
            let file = Phone.file([future], account: nil)
            let preview = try await phone.preview(file, .merge)
            #expect(preview.plan.rows[0].warnings.map(\.warning) == [.futureTimestamp])
            days.append(1)
            #expect(try await phone.preview(file, .merge).plan.rows[0].warnings.isEmpty)
            guard case .applied = try await phone.service.applyBackup(file, preview: preview, progress: nil) else {
                Issue.record("The clock alone made the preview stale")
                return
            }
        }
    }

    /// The clock moves an hour each time it is read, with a copy half an hour past what
    /// `future_timestamp` allows at the first reading.
    @Test func aRefusedApplyKeepsThePreviewsClock() async throws {
        try await TemporaryFolder.use { folder in
            let hours = Recorder<Int>()
            let phone = try Phone(folder, now: {
                hours.append(1)
                return Phone.now.addingTimeInterval(Double(hours.values.count) * 3_600)
            })
            try phone.store([Phone.copy(2)], following: nil)
            var future = Phone.copy(1)
            future.updatedAt = Timestamp.wholeSeconds(Phone.now.addingTimeInterval(25.5 * 3_600))
            let file = Phone.file([future], account: nil)
            let preview = try await phone.preview(file, .replace)
            #expect(preview.plan.rows[0].warnings.map(\.warning) == [.futureTimestamp])

            try phone.execute("UPDATE copies SET notes = 'edited'")
            guard case .stale(let fresh) = try await phone.service.applyBackup(file, preview: preview, progress: nil) else {
                Issue.record("not stale")
                return
            }
            #expect(fresh.previewedAt == preview.previewedAt)
            #expect(fresh.plan.rows[0].warnings.map(\.warning) == [.futureTimestamp])
            #expect(fresh.collectionDigest != preview.collectionDigest)
            guard case .applied = try await phone.service.applyBackup(file, preview: fresh, progress: nil) else {
                Issue.record("The clock alone made the preview stale")
                return
            }
            #expect(try phone.copies() == [future])
        }
    }

    // What can never delete

    /// Files a replace must refuse, over a phone whose every copy they lack.
    @Test(arguments: [
        BackupText.file(copies: [BackupText.copy(), BackupText.copy(["id": #""\#(BackupText.id(7))""#, "finish": #""shiny""#])]),
        BackupText.file(copies: [BackupText.copy(), BackupText.copy()]), BackupText.file(["version": "2"]), Data("{".utf8), Data(),
    ])
    func aReplaceThatIsNotCompleteNeverDeletes(_ file: Data) async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            try phone.store((1...3).map { Phone.copy($0) }, following: Self.marker)
            let contents = try phone.contents()
            let preview = try await phone.preview(file, .replace)
            #expect(!preview.plan.complete)
            #expect(try await phone.service.applyBackup(file, preview: preview, progress: nil) == .incomplete(preview))

            // Nor under a preview that claims to be complete, whether it says so itself or is another file's.
            let plan = preview.plan
            let claimed = BackupPlan(
                mode: .replace, complete: true, header: plan.header, boundAccount: plan.boundAccount, accountMatch: plan.accountMatch,
                accountChange: .unbinds, fileIssue: nil, fileIssueDetails: [:], rows: plan.rows, deletions: (1...3).map(Phone.id),
                totals: plan.totals)
            for plan in [claimed, try await phone.preview(BackupText.file(), .replace).plan] {
                let held = BackupPreview(plan: plan, previewedAt: preview.previewedAt, collectionDigest: preview.collectionDigest)
                #expect(try await phone.service.applyBackup(file, preview: held, progress: nil) == .stale(preview))
            }
            #expect(try phone.contents() == contents)
            #expect(phone.safetyBackupNames().isEmpty)
        }
    }

    // What is written

    @Test func aReplaceLeavesExactlyTheFile() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            try phone.store((1...6).map { Phone.copy($0, notes: "old", minutes: 90) }, following: Self.marker)
            // Copy 1 goes back in time and loses its notes, copy 2 is as stored, and copies 3, 5, and 6 are not named.
            let file = [Phone.copy(1), Phone.copy(2, notes: "old", minutes: 90), Phone.copy(4, notes: "changed", minutes: 90), Phone.copy(8)]
            let applied = try await phone.apply(Phone.file(file, account: Self.marker), .replace)
            #expect(applied.counts == [1, 2, 3, 1, 0, 0])
            #expect(try phone.copies() == file)
            #expect(try await phone.user.writer.read { db in
                try String.fetchAll(db, sql: "SELECT inserted_at || ' ' || updated_at FROM copies WHERE id = ?", arguments: [BackupText.id(1)])
            } == ["2026-06-01T10:00:00Z 2026-06-01T10:00:00Z"])
        }
    }

    /// More deletions, updates, and creations than one statement or one progress report covers.
    @Test func aLargeReplaceWritesEveryCopyAndReportsItsProgress() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            try phone.store((1...1_801).map { Phone.copy($0) }, following: nil)
            let file = (1_202...2_402).map { Phone.copy($0, notes: "restored") }
            let data = Phone.file(file, account: nil)
            let reads = Recorder<PortabilityProgress>(), saves = Recorder<PortabilityProgress>()
            let preview = try await phone.service.previewBackup(data, mode: .replace) { reads.append($0) }
            #expect(reads.values == [0, 500, 1_000].map { PortabilityProgress(phase: .reading, done: $0, total: 1_201) })
            guard case .applied(let applied) = try await phone.service.applyBackup(data, preview: preview, progress: { saves.append($0) }) else {
                Issue.record("not applied")
                return
            }
            #expect(applied.counts == [601, 600, 1_201, 0, 0, 0])
            #expect(try phone.copies() == file)
            #expect(saves.values.allSatisfy { $0.phase == .saving && $0.total == 2_402 })
            let done = saves.values.map(\.done)
            #expect(done.first == 0)
            #expect(done.count == 5)
            #expect(zip(done, done.dropFirst()).allSatisfy { $1 - $0 >= 500 })
        }
    }

    /// Whoever watches the collection sees the one before and the one after, never one between.
    @Test func anApplyIsOneChangeToWhoeverWatchesTheCollection() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            try phone.store((1...3).map { Phone.copy($0) }, following: Self.marker)
            let observation = ValueObservation.tracking { db in
                "\(try Copy.order(Column("id")).fetchAll(db).map(\.name)) \(try FollowedAccount.read(db).map(CopyID.text) ?? "none")"
            }
            var values = observation.values(in: phone.user.writer).makeAsyncIterator()
            #expect(try await values.next() == #"["Card 1", "Card 2", "Card 3"] \#(CopyID.text(Self.marker))"#)
            try await phone.apply(Phone.file([Phone.copy(3, name: "Renamed", minutes: 1), Phone.copy(4)], account: nil), .replace)
            #expect(try await values.next() == #"["Renamed", "Card 4"] none"#)
        }
    }

    @Test func mergingAFileTwiceChangesNothingTheSecondTime() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            try phone.store([Phone.copy(1), Phone.copy(2, notes: "newer", minutes: 9), Phone.copy(5)], following: nil)
            let file = Phone.file([Phone.copy(1, notes: "from the file", minutes: 1), Phone.copy(3), Phone.copy(4)], account: Self.marker)
            let first = try await phone.apply(file, .merge)
            #expect(first.counts == [2, 1, 0, 0, 0, 0])
            #expect(try phone.marker() == CopyID.text(Self.marker))
            let contents = try phone.contents()
            let second = try await phone.apply(file, .merge)
            #expect(second.counts == [0, 0, 0, 3, 0, 0])
            #expect(try phone.contents() == contents)
        }
    }

    // The followed account

    @Test func aMergeThatWritesNoCopyFollowsNoAccount() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            try phone.store([Phone.copy(1), Phone.copy(2, minutes: 5)], following: nil)
            let applied = try await phone.apply(Phone.file([Phone.copy(1), Phone.copy(2)], account: Self.marker), .merge)
            #expect(applied.counts == [0, 0, 0, 1, 1, 0])
            #expect(try phone.marker() == nil)
        }
    }

    @Test(arguments: [nil, marker, otherMarker], [nil, marker])
    func aReplaceThatChangesNoCopyStillFollowsTheFilesAccount(_ followed: UUID?, _ account: UUID?) async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            try phone.store([Phone.copy(1)], following: followed)
            let applied = try await phone.apply(Phone.file([Phone.copy(1)], account: account), .replace)
            #expect(applied.counts == [0, 0, 0, 1, 0, 0])
            #expect(try phone.marker() == account.map(CopyID.text))
            #expect(try phone.copies() == [Phone.copy(1)])
        }
    }

    // Fresh ids

    @Test func mergingAnotherAccountsFileTwiceAddsItsCopiesTwice() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder)
            // The file's first copy has the id of a stored one, and is newer.
            let before = [Phone.copy(1, name: "Mine"), Phone.copy(2, name: "Mine too")]
            try phone.store(before, following: Self.marker)
            let file = [Phone.copy(1, name: "Theirs", minutes: 60), Phone.copy(3, name: "Also theirs")]
            let known = Set((before + file).map(\.id))
            for round in 1...2 {
                let applied = try await phone.apply(Phone.file(file, account: Self.otherMarker), .merge)
                #expect(applied.counts == [2, 0, 0, 0, 0, 0])
                let copies = try phone.copies()
                #expect(copies.count == 2 + 2 * round)
                #expect(copies.filter { known.contains($0.id) } == before)
                let added = copies.filter { !known.contains($0.id) }
                #expect(added.allSatisfy { $0.id.uuid.6 >> 4 == 4 && $0.id.uuid.8 >> 6 == 2 })
                for copy in file { #expect(added.count { $0.name == copy.name && $0.updatedAt == copy.updatedAt } == round) }
                #expect(try phone.marker() == CopyID.text(Self.marker))
            }
        }
    }

    /// A new id is drawn again while it is one in the file, a skipped row's included, a stored
    /// one, or one just given.
    @Test func aFreshIDIsNeverOneAlreadyInUse() async throws {
        try await TemporaryFolder.use { folder in
            let ids = IDSequence([1, 4, 2, 11, 11, 3, 12].map(TestPhone.id))
            let phone = try Phone(folder, newID: { ids.next() })
            try phone.store([Phone.copy(1), Phone.copy(2)], following: Self.marker)
            func row(_ number: Int, _ finish: String) -> String {
                BackupText.copy(["id": #""\#(BackupText.id(number))""#, "name": #""Theirs \#(number)""#, "catalog_print_id": "null", "finish": #""\#(finish)""#])
            }
            let file = BackupText.file(
                ["account": #""\#(CopyID.text(Self.otherMarker))""#], copies: [row(3, "foil"), row(4, "shiny"), row(5, "foil")])
            let applied = try await phone.apply(file, .merge)
            #expect(applied.counts == [2, 0, 0, 0, 0, 1])
            #expect(try phone.copies().map { "\($0.name) \(CopyID.text($0.id))" } == [
                "Card 1 \(BackupText.id(1))", "Card 2 \(BackupText.id(2))",
                "Theirs 3 \(BackupText.id(11))", "Theirs 5 \(BackupText.id(12))",
            ])
        }
    }

    @Test func noFreshIDIsAFailureThatWritesNothing() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Phone(folder, newID: { Phone.id(1) })
            try phone.store([Phone.copy(1)], following: Self.marker)
            let contents = try phone.contents()
            let file = Phone.file([Phone.copy(2), Phone.copy(3)], account: Self.otherMarker)
            let preview = try await phone.preview(file, .merge)
            await #expect(throws: BackupApplyError.noFreshID) {
                try await phone.service.applyBackup(file, preview: preview, progress: nil)
            }
            #expect(try phone.contents() == contents)
        }
    }

    // Failures

    /// A phone with copies 1 to 4, and a replace that deletes 1 and 2, updates 3, creates 5, and moves the account.
    private static func replacing(_ folder: URL) async throws -> (phone: Phone, file: Data, preview: BackupPreview, contents: [String]) {
        let phone = try Phone(folder)
        try phone.store((1...4).map { Phone.copy($0) }, following: marker)
        let file = Phone.file([Phone.copy(3, notes: "changed"), Phone.copy(4), Phone.copy(5)], account: otherMarker)
        let preview = try await phone.preview(file, .replace)
        #expect(preview.plan.totals.counts == [1, 1, 2, 1, 0, 0])
        #expect(preview.plan.accountChange == .moves)
        return (phone, file, preview, try phone.contents())
    }

    /// The database fails each kind of write, or drops it without an error.
    @Test(arguments: ["DELETE ON copies", "UPDATE ON copies", "INSERT ON copies", "INSERT ON app_state"], ["ABORT, 'injected'", "IGNORE"])
    func aFailedWriteRollsEverythingBack(_ write: String, _ failure: String) async throws {
        try await TemporaryFolder.use { folder in
            let (phone, file, preview, contents) = try await Self.replacing(folder)
            // A deletion fails at its second copy.
            let condition = write == "DELETE ON copies" ? "WHEN OLD.id = '\(BackupText.id(2))'" : ""
            try phone.execute("CREATE TRIGGER fail BEFORE \(write) \(condition) BEGIN SELECT RAISE(\(failure)); END")
            await #expect(throws: (any Error).self) { try await phone.service.applyBackup(file, preview: preview, progress: nil) }
            #expect(try phone.contents() == contents)
            #expect(phone.safetyBackupNames().isEmpty)

            // Nothing is left behind that stops the next try.
            try phone.execute("DROP TRIGGER fail")
            guard case .applied = try await phone.service.applyBackup(file, preview: preview, progress: nil) else {
                Issue.record("not applied")
                return
            }
            #expect(try phone.copies().map(\.id) == [3, 4, 5].map(Phone.id))
        }
    }

    /// A row that is not where the plan has it, here because of a trigger, is neither overwritten
    /// by a create nor brought back by an update.
    @Test(arguments: [
        (
            "INSERT INTO copies (id, game, name, finish, condition, inserted_at, updated_at) SELECT '\(BackupText.id(5))', game, name, "
                + "finish, condition, inserted_at, updated_at FROM copies WHERE id = '\(BackupText.id(4))'",
            "UNIQUE constraint failed: copies.id"
        ),
        ("DELETE FROM copies WHERE id = '\(BackupText.id(3))'", "Key not found in table copies"),
    ])
    func aRowThatIsNotAsPlannedStopsTheApply(_ change: String, _ failure: String) async throws {
        try await TemporaryFolder.use { folder in
            let (phone, file, preview, contents) = try await Self.replacing(folder)
            try phone.execute(
                "CREATE TRIGGER change AFTER DELETE ON copies WHEN OLD.id = '\(BackupText.id(2))' BEGIN \(change); END")
            let error = await #expect(throws: (any Error).self) {
                try await phone.service.applyBackup(file, preview: preview, progress: nil)
            }
            #expect(error.map { "\($0)" }?.contains(failure) == true, "\(String(describing: error))")
            #expect(try phone.contents() == contents)
            #expect(phone.safetyBackupNames().isEmpty)
        }
    }
}
