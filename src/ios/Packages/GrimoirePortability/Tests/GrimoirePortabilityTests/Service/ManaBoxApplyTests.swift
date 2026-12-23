// Applies of a ManaBox file through the collection's add path, on a user database in a file and
// a catalog file (design, Decision 9).
import Foundation
import GRDB
import GrimoireCollection
import GrimoireData
import Testing
@testable import GrimoirePortability

@Suite(.timeLimit(.minutes(5))) struct ManaBoxApplyTests {
    private typealias Phone = TestPhone
    private static let bolt = UUID(uuidString: "b14fae63-2e82-49c1-8e62-d84a65f27479")!
    private static let snapcaster = UUID(uuidString: "22b36ad5-bf4d-436a-9c3c-fa4acd0052fe")!
    /// The copies of the `collection-export` case, as `shown` shows them.
    private static let exported = [
        "Delver of Secrets // Insectile Aberration SLD 2367 a808459c-f086-4cb6-a53e-4b9e196c1000 nonfoil mint",
        "Fire // Ice UMA 225 3f822331-315e-4297-bb69-f1069032c6c5 foil moderately_played",
        "Fire // Ice UMA 225 3f822331-315e-4297-bb69-f1069032c6c5 foil moderately_played",
        "Fire // Ice UMA 225 3f822331-315e-4297-bb69-f1069032c6c5 foil moderately_played",
        "Lightning Bolt STA 105 b14fae63-2e82-49c1-8e62-d84a65f27479 foil near_mint",
        "Lightning Bolt STA 105 b14fae63-2e82-49c1-8e62-d84a65f27479 foil near_mint",
        "Snapcaster Mage INR 478 22b36ad5-bf4d-436a-9c3c-fa4acd0052fe nonfoil light_played",
        "Zilortha, Strength Incarnate IKO 275 9a0639a0-c898-4a07-975c-a02bdd53175b nonfoil damaged",
    ]

    private static func shown(_ copy: Copy) -> String {
        [
            copy.name, copy.setCode, copy.collectorNumber, copy.catalogPrintID.map(CopyID.text), copy.finish.rawValue,
            copy.condition.rawValue, copy.notes,
        ].compactMap { $0 }.joined(separator: " ")
    }

    private static func phone(
        _ folder: URL, newID: @escaping @Sendable () -> UUID = { UUID() }, prints: (EffectivePrintCatalog) -> any PrintCatalog = { $0 }
    ) throws -> Phone {
        let store = try TemporaryCatalog(FixturePrintCatalog(folder: ManaBoxContract.folder).facts.values, in: folder).store
        return try Phone(folder, store: store, newID: newID, prints: prints)
    }

    private static func export() throws -> Data { try ContractFixtures.data("\(ManaBoxContract.folder)/collection-export.csv") }

    private static func file(_ rows: String..., columns: String? = nil) -> Data { file(rows, columns: columns) }

    /// `columns` are named after the required ones.
    private static func file(_ rows: [String], columns: String? = nil) -> Data {
        let header = ["Name,Set code,Collector number,Foil,Quantity,Scryfall ID", columns].compactMap { $0 }.joined(separator: ",")
        return Data(([header] + rows).map { "\($0)\n" }.joined().utf8)
    }

    /// Previews and applies at once; the import must be applied.
    @discardableResult
    private static func apply(_ file: Data, to phone: Phone) async throws -> ManaBoxApplied {
        let outcome = try await phone.service.applyManaBox(file, preview: try await phone.service.previewManaBox(file))
        guard case .applied(let applied) = outcome else { throw FixtureError("The import was not applied: \(outcome)") }
        return applied
    }

    // What is added

    @Test func theExportsCopiesAreAdded() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            try phone.store([], following: Phone.marker)
            #expect(try await Self.apply(Self.export(), to: phone) == ManaBoxApplied(copiesAdded: 8, groupsTouched: 5, rowsSkipped: 0))
            let copies = try phone.copies()
            #expect(copies.map(Self.shown).sorted() == Self.exported)
            #expect(copies.allSatisfy { $0.game == "mtg" && $0.notes == nil })
            #expect(try await phone.user.writer.read { try String.fetchAll($0, sql: "SELECT DISTINCT inserted_at || ' ' || updated_at FROM copies") }
                == ["2026-12-08T10:15:30Z 2026-12-08T10:15:30Z"])
            #expect(try phone.marker() == CopyID.text(Phone.marker))
        }
    }

    // The add requests

    private static func request(_ print: UUID, _ finish: Finish, _ condition: Condition, _ count: Int) -> AddCopiesRequest {
        AddCopiesRequest(identity: .print(print), finish: .exactly(finish), condition: condition, notes: nil, count: count, source: .import)
    }

    /// The service stores no source, so this holds the requests to it too.
    @Test func eachGroupIsOneRequestInTheOrderOfItsFirstRow() async throws {
        try await TemporaryFolder.use { folder in
            let bolt = "Lightning Bolt,STA,105", snapcaster = "Snapcaster Mage,INR,478"
            let preview = try await Self.phone(folder).service.previewManaBox(Self.file(
                "\(snapcaster),normal,1,,good", "\(bolt),foil,2,,", "Nobody,STA,105,foil,100,,", "\(bolt),normal,4,,", "\(snapcaster),normal,8,,good",
                "\(bolt),foil,16,\(CopyID.text(Self.bolt)),near_mint", "\(bolt),foil,32,,mint", "\(bolt),normal,64,,",
                "\(bolt),foil,128,,", columns: "Condition"))
            #expect(preview.complete)
            #expect(CollectionPortability.addRequests(preview) == [
                Self.request(Self.snapcaster, .nonfoil, .moderatelyPlayed, 9), Self.request(Self.bolt, .foil, .nearMint, 146),
                Self.request(Self.bolt, .nonfoil, .nearMint, 68), Self.request(Self.bolt, .foil, .mint, 32),
            ])
        }
    }

    @Test(arguments: [
        (Array(repeating: 1, count: 3_000), [3_000]), ([2_500, 2_500], [5_000]), ([3_000, 2_001], [5_000, 1]),
        (Array(repeating: 2_500, count: 10), Array(repeating: 5_000, count: 5)),
    ])
    func aGroupIsSplitOnlyAtTheMostARequestTakes(_ rows: [Int], _ requests: [Int]) async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            // Another group's row between them changes nothing.
            var lines = rows.map { "Lightning Bolt,STA,105,foil,\($0)," }
            if rows.reduce(0, +) < 25_000 { lines.insert("Snapcaster Mage,INR,478,normal,1,", at: 1) }
            let file = Self.file(lines)
            let sent = CollectionPortability.addRequests(try await phone.service.previewManaBox(file))
            #expect(sent.filter { $0.identity == .print(Self.bolt) } == requests.map { Self.request(Self.bolt, .foil, .nearMint, $0) })
            #expect(sent.count == requests.count + lines.count - rows.count)

            let total = rows.reduce(0, +) + lines.count - rows.count
            #expect(try await Self.apply(file, to: phone)
                == ManaBoxApplied(copiesAdded: total, groupsTouched: 1 + lines.count - rows.count, rowsSkipped: 0))
            #expect(try await phone.user.writer.read { try StoredCopies.count($0) } == total)
        }
    }

    /// GrimoireCollection does not publish its limit.
    @Test func aRequestTakesExactlyTheCopiesTheAddPathDoes() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder), most = CollectionPortability.copiesPerRequest
            await #expect(throws: CollectionError.invalidCount) {
                try await phone.service.collection.addBatch([Self.request(Self.bolt, .foil, .nearMint, most + 1)])
            }
            #expect(try await phone.service.collection.addBatch([Self.request(Self.bolt, .foil, .nearMint, most)])[0].addedCopyIDs.count == most)
        }
    }

    /// Random files stored through the service, and through the add path with one request per row.
    @Test(arguments: 1...12) func joiningRowsStoresWhatOneRequestPerRowWould(_ seed: UInt64) async throws {
        var random = SeededRandom(seed: seed)
        let cards = [
            "Lightning Bolt,STA,105", "Snapcaster Mage,INR,478", "Fire // Ice,UMA,225", "Nobody,STA,105",
        ].prefix(Int.random(in: 1...4, using: &random))
        let rows = (0..<Int.random(in: 1...30, using: &random)).map { _ in
            let count = Int.random(in: 0..<10, using: &random) == 0 ? Int.random(in: 1_500...2_500, using: &random) : Int.random(in: 0...9, using: &random)
            let finish = ["foil", "normal", "etched"].randomElement(using: &random)!, condition = ["", "mint", "good"].randomElement(using: &random)!
            return "\(cards.randomElement(using: &random)!),\(finish),\(count),,\(condition)"
        }
        // One row that is always there to import.
        let file = Self.file(["Lightning Bolt,STA,105,foil,3,,"] + rows, columns: "Condition")
        try await TemporaryFolder.use { folder in
            try await TemporaryFolder.use { otherFolder in
                let joined = try Self.phone(folder), rowByRow = try Self.phone(otherFolder)
                let preview = try await rowByRow.service.previewManaBox(file)
                try #require(preview.complete)
                let results = try await rowByRow.service.collection.addBatch(preview.rows.filter { $0.status == .importable }.map { row in
                    Self.request(try #require(row.print).id, try #require(row.finish), try #require(row.condition), try #require(row.copies))
                })
                func stored(_ phone: Phone) throws -> [String] {
                    try phone.copies().map { "\(Self.shown($0)) \($0.game) \($0.insertedAt) \($0.updatedAt)" }.sorted()
                }
                let applied = try await Self.apply(file, to: joined)
                #expect(try stored(joined) == stored(rowByRow))
                #expect(applied == ManaBoxApplied(
                    copiesAdded: results.reduce(0) { $0 + $1.addedCopyIDs.count },
                    groupsTouched: Set(results.map { Self.shown($0.group.copies[0]) }).count, rowsSkipped: preview.totals.skippedRows))
            }
        }
    }

    /// Every shared case through the service: what the preview shows is what is stored.
    @Test func everyPhoneCaseAddsWhatItsPreviewShows() async throws {
        var ran = 0
        for item in try ManaBoxContract.load().phoneCases {
            let name = Comment(rawValue: item.name)
            try await TemporaryFolder.use { folder in
                let phone = try Self.phone(folder)
                let before = [Phone.copy(1), Phone.copy(2, notes: "mine", minutes: 5)]
                try phone.store(before, following: Phone.marker)
                let contents = try phone.contents()
                let file = try item.file.data(in: ManaBoxContract.self)
                let preview = try await phone.service.previewManaBox(file)
                #expect(try phone.contents() == contents, name)
                let outcome = try await phone.service.applyManaBox(file, preview: preview)
                guard item.expect.complete else {
                    #expect(outcome == .incomplete(preview), name)
                    #expect(try phone.contents() == contents, name)
                    return
                }
                let known = Set(before.map(\.id)), copies = try phone.copies()
                #expect(copies.filter { known.contains($0.id) } == before, name)
                let added = copies.filter { !known.contains($0.id) }.map(Self.shown)
                #expect(outcome == .applied(ManaBoxApplied(
                    copiesAdded: added.count, groupsTouched: Set(added).count, rowsSkipped: item.expect.totals.skippedRows)), name)
                #expect(added.sorted() == item.expect.rows.filter { $0.status == "importable" }.flatMap { row in
                    let print = preview.rows.first { $0.line == row.line }?.print
                    let texts = [print?.name, row.setCode, row.collectorNumber, row.printId, row.finish, row.condition]
                    return repeatElement(texts.compactMap { $0 }.joined(separator: " "), count: row.copies ?? 0)
                }.sorted(), name)
                #expect(try phone.marker() == CopyID.text(Phone.marker), name)
            }
            ran += 1
        }
        #expect(ran == 22)
    }

    @Test func theCopiesJoinAMatchingGroup() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            var matching = Phone.copy(1, name: "Lightning Bolt", print: Self.bolt)
            matching.collectorNumber = "105"
            matching.condition = .nearMint
            var noted = matching
            noted.id = Phone.id(2)
            noted.notes = "signed"
            try phone.store([matching, noted], following: nil)
            // Two rows of one group count as one.
            let row = "Lightning Bolt,STA,105,foil,2,"
            let applied = try await Self.apply(Self.file(row, "Nobody,STA,105,foil,1,", row), to: phone)
            #expect(applied == ManaBoxApplied(copiesAdded: 4, groupsTouched: 1, rowsSkipped: 1))
            let groups = try await phone.service.collection.snapshot(CollectionQuery()).groups
            #expect(groups.map(\.copyCount).sorted() == [1, 5])
            #expect(groups.first { $0.copyCount == 5 }?.copies.contains(matching) == true)
            #expect(groups.first { $0.copyCount == 1 }?.copies == [noted])
        }
    }

    @Test func applyingTwiceDoublesTheCopies() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            try phone.store([Phone.copy(1)], following: Phone.marker)
            let first = try await Self.apply(Self.export(), to: phone)
            let once = try phone.copies()
            #expect(try await Self.apply(Self.export(), to: phone) == first)
            let twice = try phone.copies()
            #expect(twice.count == 17)
            let known = Set(once.map(\.id))
            #expect(twice.filter { known.contains($0.id) } == once)
            #expect(twice.filter { $0.id != Phone.id(1) }.map(Self.shown).sorted() == (Self.exported + Self.exported).sorted())
            #expect(try phone.marker() == CopyID.text(Phone.marker))
        }
    }

    /// Whoever watches the collection sees none of the import or all of it.
    @Test func anApplyIsOneChangeToWhoeverWatchesTheCollection() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            var counts = ValueObservation.tracking { try StoredCopies.count($0) }.values(in: phone.user.writer).makeAsyncIterator()
            #expect(try await counts.next() == 0)
            try await Self.apply(Self.export(), to: phone)
            #expect(try await counts.next() == 8)
        }
    }

    // A change since the preview

    @Test func aFinishDroppedSinceThePreviewIsStale() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            let file = try Self.export()
            let preview = try await phone.service.previewManaBox(file)
            try await phone.user.writer.write { try refresh(Self.bolt, finishes: [.nonfoil], in: $0) }
            let contents = try phone.contents()

            let outcome = try await phone.service.applyManaBox(file, preview: preview)
            let fresh = try await phone.service.previewManaBox(file)
            #expect(fresh.issues.map(\.code) == ["finish_unavailable", "attribute_not_recorded"])
            #expect(outcome == .stale(fresh))
            #expect(try phone.contents() == contents)

            let applied = try await phone.service.applyManaBox(file, preview: fresh)
            #expect(applied == .applied(ManaBoxApplied(copiesAdded: 6, groupsTouched: 4, rowsSkipped: 1)))
            #expect(try phone.copies().map(Self.shown).sorted() == Self.exported.filter { !$0.contains("Bolt") })
        }
    }

    /// The refresh lands after the apply compared the previews: the add path refuses the whole batch.
    @Test func aFinishDroppedAfterTheComparisonIsStale() async throws {
        try await TemporaryFolder.use { folder in
            let user = try UserDatabase(url: folder.appending(path: "user.sqlite"))
            let phone = try Self.phone(folder, prints: { catalog in
                SpyPrintCatalog(catalog: catalog, afterPrints: { count in
                    // The preview asks first, and the apply's rebuild second.
                    if count == 2 { try user.writer.write { try refresh(Self.snapcaster, finishes: [.foil], in: $0) } }
                })
            })
            let file = try Self.export()
            let outcome = try await phone.service.applyManaBox(file, preview: try await phone.service.previewManaBox(file))
            let fresh = try await phone.service.previewManaBox(file)
            #expect(fresh.totals.skippedRows == 1)
            #expect(outcome == .stale(fresh))
            #expect(try phone.copies() == [])
        }
    }

    @Test func anotherFileThanThePreviewedOneIsStale() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            let preview = try await phone.service.previewManaBox(Self.export())
            let refused = Data()
            for file in [Self.file("Lightning Bolt,STA,105,foil,2,"), refused] {
                #expect(try await phone.service.applyManaBox(file, preview: preview) == .stale(phone.service.previewManaBox(file)))
            }
            // Nor does a preview that claims to be complete add a file that is not.
            let claimed = ManaBoxPreview(complete: true, rows: preview.rows, issues: [], totals: preview.totals)
            #expect(try await phone.service.applyManaBox(refused, preview: claimed) == .stale(phone.service.previewManaBox(refused)))
            #expect(try phone.copies() == [])
        }
    }

    /// The other two reads are for the backup's transaction (design, Decision 1).
    @Test func theApplyReadsTheCatalogOnlyOutsideATransaction() async throws {
        try await TemporaryFolder.use { folder in
            let calls = Recorder<Recorder<SpyPrintCatalog.Call>>()
            let phone = try Self.phone(folder, prints: { catalog in
                let spy = SpyPrintCatalog(catalog: catalog)
                calls.append(spy.calls)
                return spy
            })
            // One row by id, one by set and number.
            let file = Self.file("Lightning Bolt,STA,105,foil,2,\(CopyID.text(Self.bolt))", "Snapcaster Mage,INR,478,normal,1,")
            let spied = try #require(calls.values.first)
            #expect(try await Self.apply(file, to: phone).copiesAdded == 3)
            #expect(spied.values == [.prints([Self.bolt]), .setCodes, .prints([Self.bolt]), .setCodes])
        }
    }

    // Failures

    /// What the database was asked on its writer, from here on.
    private static func traced(_ phone: Phone) async throws -> Recorder<String> {
        let statements = Recorder<String>()
        try await phone.user.writer.writeWithoutTransaction { db in
            try db.execute(sql: "PRAGMA user_version = 7")
            db.trace { statements.append("\($0)") }
        }
        return statements
    }

    private static func isCleanedUp(_ statements: Recorder<String>) -> Bool { statements.values.contains("PRAGMA user_version = 7") }

    @Test func aFailedWriteAddsNothingCleansUpAndThrowsItsOwnError() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            try phone.store([Phone.copy(1)], following: Phone.marker)
            let file = try Self.export()
            let preview = try await phone.service.previewManaBox(file)
            // The last row fails, once the others are written.
            try phone.execute("CREATE TRIGGER fail BEFORE INSERT ON copies WHEN NEW.set_code = 'IKO' BEGIN SELECT RAISE(ABORT, 'injected'); END")
            let contents = try phone.contents()
            let statements = try await Self.traced(phone)
            let error = await #expect(throws: DatabaseError.self) { try await phone.service.applyManaBox(file, preview: preview) }
            #expect(error?.message == "injected")
            // Awaited: it has run by the time the error arrives.
            #expect(Self.isCleanedUp(statements))
            #expect(try phone.contents() == contents)
            #expect(try await phone.user.writer.read { try Int.fetchOne($0, sql: "PRAGMA user_version") } == 7)

            // Nothing is left behind that stops the next try.
            try phone.execute("DROP TRIGGER fail")
            #expect(try await Self.apply(file, to: phone).copiesAdded == 8)
            #expect(try phone.copies().count == 9)
        }
    }

    /// The import's task is canceled as it writes, and the database does nothing more for it.
    @Test func aCanceledImportStillCleansUp() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder, newID: {
                withUnsafeCurrentTask { $0?.cancel() }
                return UUID()
            })
            try phone.store([Phone.copy(1)], following: Phone.marker)
            let contents = try phone.contents()
            let file = try Self.export()
            let preview = try await phone.service.previewManaBox(file)
            let statements = try await Self.traced(phone)
            let apply = Task { try await phone.service.applyManaBox(file, preview: preview) }
            await #expect(throws: CancellationError.self) { try await apply.value }
            #expect(apply.isCancelled)
            #expect(Self.isCleanedUp(statements))
            #expect(try phone.contents() == contents)
        }
    }

    /// Neither a stale import nor an applied one has a failed commit to undo.
    @Test func onlyAFailureCleansUp() async throws {
        try await TemporaryFolder.use { folder in
            let phone = try Self.phone(folder)
            let file = try Self.export()
            let preview = try await phone.service.previewManaBox(file)
            let statements = try await Self.traced(phone)
            #expect(try await phone.service.applyManaBox(Data(), preview: preview) == .stale(phone.service.previewManaBox(Data())))
            #expect(try await phone.service.applyManaBox(file, preview: preview)
                == .applied(ManaBoxApplied(copiesAdded: 8, groupsTouched: 5, rowsSkipped: 0)))
            #expect(!Self.isCleanedUp(statements))
        }
    }
}

/// SplitMix64: the same numbers each time for the same seed.
private struct SeededRandom: RandomNumberGenerator {
    var seed: UInt64

    mutating func next() -> UInt64 {
        seed &+= 0x9E37_79B9_7F4A_7C15
        var value = seed
        value = (value ^ (value >> 30)) &* 0xBF58_476D_1CE4_E5B9
        value = (value ^ (value >> 27)) &* 0x94D0_49BB_1331_11EB
        return value ^ (value >> 31)
    }
}
