// The phone writer's exact bytes (design, Decision 4). The shared states/ files are its goldens.
import Foundation
import GrimoireData
import System
import Testing
@testable import GrimoirePortability

@Suite struct BackupWriterTests {
    private func copy(_ number: Int, notes: String? = nil) throws -> Copy {
        let time = Date(timeIntervalSince1970: 1_780_308_000)
        return Copy(
            id: try #require(UUID(uuidString: BackupText.id(number))), name: "Bolt", setCode: nil, collectorNumber: nil,
            catalogPrintID: nil, finish: .foil, notes: notes, insertedAt: time, updatedAt: time)
    }

    private func encoded(_ copies: [Copy], account: UUID? = nil) -> String {
        String(decoding: BackupWriter.encode(copies, exportedAt: Date(timeIntervalSince1970: 1_780_308_000), source: "ios", account: account), as: UTF8.self)
    }

    private static let firstLine =
        #"{"format":"grimoire-collection-backup","version":1,"exported_at":"2026-06-01T10:00:00Z","source":"ios","account":null,"copies":["# + "\n"

    // Goldens

    @Test func everyStateFileIsWrittenByteForByte() throws {
        let folder = "\(BackupContract.folder)/states"
        let names = try FileManager.default.contentsOfDirectory(atPath: ContractFixtures.root.appending(path: folder).path()).sorted()
        #expect(names.contains("escapes.grimoirebackup"))
        #expect(names.count == 37)
        #expect(names.count { $0.hasSuffix(".ios.grimoirebackup") } == 2)
        try TemporaryFolder.use { temporary in
            for name in names {
                let golden = try ContractFixtures.data("\(folder)/\(name)")
                let document = BackupReader.read(golden)
                let header = try #require(document.header, "\(name)")
                let exportedAt = try #require(Timestamp.date(from: header.exportedAt))
                let copies = document.rows.compactMap(\.copy)
                #expect(copies.count == header.copyCount)
                #expect(header.account != nil)

                var expected = golden
                if name.hasSuffix(".ios.grimoirebackup") {
                    #expect(header.source == "ios")
                } else {
                    let source = try #require(expected.firstRange(of: Data(#""source":"web""#.utf8)), "\(name)")
                    #expect(source.lowerBound < (expected.firstIndex(of: 0x0A) ?? 0))
                    expected.replaceSubrange(source, with: Data(#""source":"ios""#.utf8))
                }
                // The writer orders the copies itself.
                let reversed = Array(copies.reversed())
                #expect(BackupWriter.encode(reversed, exportedAt: exportedAt, source: "ios", account: header.account) == expected, "\(name)")
                let url = temporary.appending(path: name)
                try BackupWriter.write(reversed, exportedAt: exportedAt, source: "ios", account: header.account, to: url, progress: nil)
                #expect(try Data(contentsOf: url) == expected, "\(name)")
            }
        }
    }

    // Layout

    @Test func anEmptyCollectionHasNoCopyLine() {
        #expect(encoded([]) == Self.firstLine + "]}\n")
    }

    @Test func theAccountIsWrittenInLowerCaseAfterTheSource() throws {
        let marker = try #require(UUID(uuidString: "34C20E5A-40F3-57E0-A0E4-35661196B308"))
        #expect(encoded([], account: marker) == Self.firstLine.replacing("null", with: #""34c20e5a-40f3-57e0-a0e4-35661196b308""#) + "]}\n")
    }

    @Test func aCopyIsWrittenWithEveryMemberAndAnUnresolvedPrintAsItIs() throws {
        var linked = try copy(2, notes: "e\u{301}")
        linked.id = try #require(UUID(uuidString: "ABCDEF00-0000-4000-8000-00000000000A"))
        linked.setCode = "NEW"
        linked.collectorNumber = "1a"
        linked.catalogPrintID = UUID(uuidString: "FFFFFFFF-FFFF-4FFF-8FFF-FFFFFFFFFFFF")
        let expected = Self.firstLine
            + #"{"id":"00000000-0000-4000-8000-000000000001","game":"mtg","name":"Bolt","set_code":null,"collector_number":null,"#
            + #""catalog_print_id":null,"finish":"foil","condition":"near_mint","notes":null,"inserted_at":"2026-06-01T10:00:00Z","#
            + #""updated_at":"2026-06-01T10:00:00Z"},"# + "\n"
            + #"{"id":"abcdef00-0000-4000-8000-00000000000a","game":"mtg","name":"Bolt","set_code":"NEW","collector_number":"1a","#
            + #""catalog_print_id":"ffffffff-ffff-4fff-8fff-ffffffffffff","finish":"foil","condition":"near_mint","notes":"e\#u{301}","#
            + #""inserted_at":"2026-06-01T10:00:00Z","updated_at":"2026-06-01T10:00:00Z"}"# + "\n]}\n"
        let written = encoded([linked, try copy(1)])
        #expect(PortabilityText.isSame(written, expected))
    }

    // Files

    @Test(arguments: [0, 1, 499, 500, 999, 1_000, 1_001, 2_000, 2_300])
    func aFileWrittenInChunksEqualsTheWholeAndReportsEvery500(_ count: Int) throws {
        let copies = try (0..<count).map { try copy($0 + 1) }
        let reports = Recorder<Int>()
        try TemporaryFolder.use { folder in
            let url = folder.appending(path: "backup")
            let time = Date(timeIntervalSince1970: 1_780_308_000)
            try BackupWriter.write(copies, exportedAt: time, source: "ios", account: nil, to: url) { reports.append($0) }
            #expect(try String(contentsOf: url, encoding: .utf8) == encoded(copies))
        }
        #expect(reports.values == Array(stride(from: 500, through: count, by: 500)))
    }

    @Test func anExistingFileIsNeverOverwritten() throws {
        try TemporaryFolder.use { folder in
            let url = folder.appending(path: "backup")
            try Data("kept".utf8).write(to: url)
            #expect(throws: Errno.fileExists) {
                try BackupWriter.write([], exportedAt: .now, source: "ios", account: nil, to: url, progress: nil)
            }
            #expect(try Data(contentsOf: url) == Data("kept".utf8))
        }
    }

    @Test func aFolderThatIsNotThereFails() throws {
        try TemporaryFolder.use { folder in
            #expect(throws: Errno.noSuchFileOrDirectory) {
                try BackupWriter.write(
                    [], exportedAt: .now, source: "ios", account: nil, to: folder.appending(path: "none/backup"), progress: nil)
            }
        }
    }

    @Test(arguments: [(BackupFileStep.create, 1), (.write, 1), (.write, 2), (.write, 3), (.synchronize, 1), (.close, 1)])
    func aFailureAtAnyStepSurfacesAndLeavesNoFile(_ step: BackupFileStep, _ occurrence: Int) throws {
        let copies = try (1...2_500).map { try copy($0) }
        let steps = Recorder<BackupFileStep>()
        try TemporaryFolder.use { folder in
            #expect(throws: FixtureError.self) {
                try BackupWriter.write(
                    to: folder.appending(path: "backup"), exportedAt: .now, source: "ios", account: nil, progress: nil,
                    before: { current in
                        steps.append(current)
                        if current == step, steps.values.count(where: { $0 == step }) == occurrence { throw FixtureError("injected") }
                    },
                    copies: { append in for copy in copies { try append(copy) } })
            }
            let left = try FileManager.default.contentsOfDirectory(atPath: folder.path())
            #expect(left.isEmpty)
        }
        #expect(steps.values.last == step)
    }

    /// The system's own errors, not a hook's: the file's descriptor is swapped for one that
    /// cannot be written, or a pipe, which cannot be synchronized.
    @Test(arguments: [BackupFileStep.write, .synchronize])
    func anErrorOfTheSystemSurfacesAndLeavesNoFile(_ step: BackupFileStep) throws {
        let pipe = Pipe()
        let unwritable = try FileDescriptor.open("/dev/null", .readOnly)
        defer { try? unwritable.close() }
        let replacement = step == .write ? unwritable.rawValue : pipe.fileHandleForWriting.fileDescriptor
        try TemporaryFolder.use { folder in
            let url = folder.appending(path: "backup")
            #expect(throws: (any Error).self) {
                try BackupWriter.write(
                    to: url, exportedAt: .now, source: "ios", account: nil, progress: nil,
                    before: { current in
                        if current == step { dup2(replacement, try #require(OpenFile(url)).descriptor) }
                    },
                    copies: { _ in })
            }
            let left = try FileManager.default.contentsOfDirectory(atPath: folder.path())
            #expect(left.isEmpty)
        }
    }

    @Test func aFailureClosesTheFile() throws {
        try TemporaryFolder.use { folder in
            let url = folder.appending(path: "backup")
            let files = Recorder<OpenFile>()
            #expect(throws: FixtureError.self) {
                try BackupWriter.write(
                    to: url, exportedAt: .now, source: "ios", account: nil, progress: nil,
                    before: { step in
                        guard step == .write else { return }
                        files.append(try #require(OpenFile(url)))
                        throw FixtureError("injected")
                    },
                    copies: { _ in })
            }
            let file = try #require(files.values.first)
            #expect(!file.isOpen)
        }
    }

    #if os(macOS)
    /// In a process of its own: closing the descriptor early frees its number, which another
    /// test could take before the writer closes it.
    @Test func anErrorOfTheCloseSurfacesAndLeavesNoFile() async {
        await #expect(processExitsWith: .success) {
            try TemporaryFolder.use { folder in
                let url = folder.appending(path: "backup")
                var thrown: (any Error)?
                do {
                    try BackupWriter.write(
                        to: url, exportedAt: .now, source: "ios", account: nil, progress: nil,
                        before: { step in
                            if step == .close, let file = OpenFile(url) { close(file.descriptor) }
                        },
                        copies: { _ in })
                } catch { thrown = error }
                let left = try FileManager.default.contentsOfDirectory(atPath: folder.path())
                guard thrown as? Errno == .badFileDescriptor, left.isEmpty else { exit(EXIT_FAILURE) }
            }
        }
    }
    #endif

    @Test func aFailureToGiveTheCopiesLeavesNoFile() throws {
        try TemporaryFolder.use { folder in
            #expect(throws: FixtureError.self) {
                try BackupWriter.write(
                    to: folder.appending(path: "backup"), exportedAt: .now, source: "ios", account: nil, progress: nil,
                    copies: { append in
                        for number in 1...1_500 { try append(try copy(number)) }
                        throw FixtureError("injected")
                    })
            }
            let left = try FileManager.default.contentsOfDirectory(atPath: folder.path())
            #expect(left.isEmpty)
        }
    }
}
