// Reading a chosen or opened file, and offering a written backup (design, Decision 11 and Global
// Constraints, "Limits"): the size is checked before anything is read, the read is bounded
// whatever the size said, and the file's security scope ends exactly once on every path.
import CoreTransferable
import Foundation
import GrimoirePortability
import Synchronization
import Testing
import UniformTypeIdentifiers

@testable import Grimoire

/// What a reader did, in order.
final class FileSteps: Sendable {
    enum Step: Equatable { case start, facts, read(maxBytes: Int, onMainThread: Bool), stop }

    private let list = Mutex<[Step]>([])

    var all: [Step] { list.withLock { $0 } }
    var reads: Int { all.count { if case .read = $0 { true } else { false } } }

    func add(_ step: Step) { list.withLock { $0.append(step) } }
}

extension ImportFileReader {
    /// The real reader, noting its steps. The system grants a scope when `grantsScope`; `facts`
    /// and `contents` stand in for the file system's answers when given.
    static func spy(
        _ steps: FileSteps, grantsScope: Bool = true, facts: Facts? = nil,
        contents: (@Sendable (URL, Int) throws -> Data)? = nil
    ) -> ImportFileReader {
        let real = ImportFileReader()
        return ImportFileReader(
            startAccess: { _ in
                steps.add(.start)
                return grantsScope
            },
            stopAccess: { _ in steps.add(.stop) },
            facts: { url in
                steps.add(.facts)
                return facts ?? real.facts(url)
            },
            contents: { url, maxBytes in
                steps.add(.read(maxBytes: maxBytes, onMainThread: Thread.isMainThread))
                return try (contents ?? real.contents)(url, maxBytes)
            })
    }
}

enum BackupFixture {
    /// A committed backup of `src/contracts/collection-backup/v1/states/`.
    static func data(_ name: String) throws -> Data {
        let source = URL(filePath: #filePath).deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
            .deletingLastPathComponent()
        return try Data(contentsOf: source.appending(path: "contracts/collection-backup/v1/states/\(name).grimoirebackup"))
    }
}

struct FileAccessTests {
    private static let kinds: [(ImportFileKind, Int)] = [(.backup, 67_108_864), (.manaBoxCSV, 2_097_152)]

    private static func file(_ data: Data, named name: String, in folder: ScratchFolder) throws -> URL {
        let url = folder.url.appending(path: name)
        try data.write(to: url)
        return url
    }

    /// A file of `size` bytes that takes no disk space.
    private static func sparseFile(size: Int, in folder: ScratchFolder) throws -> URL {
        let url = try file(Data(), named: "large", in: folder)
        let handle = try FileHandle(forWritingTo: url)
        try handle.truncate(atOffset: UInt64(size))
        try handle.close()
        return url
    }

    @Test(arguments: kinds)
    func aFileOverItsLimitIsRefusedBySizeWithoutBeingRead(_ kind: ImportFileKind, _ limit: Int) async throws {
        let folder = try ScratchFolder()
        let url = try Self.sparseFile(size: limit + 1, in: folder)
        let steps = FileSteps()
        await #expect(throws: ImportFileProblem.tooLarge) {
            try await ImportFileReader.spy(steps).read(url, as: kind)
        }
        #expect(steps.all == [.start, .facts, .stop])
    }

    @Test(arguments: kinds)
    func aFileAtItsLimitIsReadWhole(_ kind: ImportFileKind, _ limit: Int) async throws {
        let folder = try ScratchFolder()
        let url = try Self.sparseFile(size: limit, in: folder)
        #expect(try await ImportFileReader().read(url, as: kind).count == limit)
    }

    @Test(arguments: kinds, [nil, 10])
    func aFileLargerThanItsSizeSaidIsStillRefused(_ kind: (ImportFileKind, Int), _ size: Int?) async throws {
        let folder = try ScratchFolder()
        let url = try Self.sparseFile(size: 3 * kind.1, in: folder)
        let steps = FileSteps()
        let reader = ImportFileReader.spy(steps, facts: .init(size: size, isDownloaded: true))
        await #expect(throws: ImportFileProblem.tooLarge) { try await reader.read(url, as: kind.0) }
        #expect(steps.all == [.start, .facts, .read(maxBytes: kind.1 + 1, onMainThread: false), .stop])
        // The read itself stops at the bytes it is given.
        #expect(try ImportFileReader().contents(url, kind.1 + 1).count == kind.1 + 1)
    }

    @Test func aFileWhoseSizeIsUnknownIsReadWhenItFits() async throws {
        let folder = try ScratchFolder()
        let url = try Self.file(Data("abc".utf8), named: "a", in: folder)
        let reader = ImportFileReader.spy(FileSteps(), facts: .init(size: nil, isDownloaded: true))
        #expect(try await reader.read(url, as: .backup) == Data("abc".utf8))
    }

    @Test(arguments: ["backup.json", "backup.JSON", "backup.txt", "backup"])
    func aBackupIsReadByItsContentWhateverItsName(_ name: String) async throws {
        let folder = try ScratchFolder()
        let backup = try BackupFixture.data("merge-before")
        let url = try Self.file(backup, named: name, in: folder)
        let read = try await ImportFileReader().read(url, as: .backup)
        #expect(read == backup)
        let document = BackupReader.read(read)
        #expect(document.fileIssue == nil)
        #expect(document.header != nil)
    }

    @Test func aFileIsReadOffTheMainThreadInsideItsScope() async throws {
        let folder = try ScratchFolder()
        let url = try Self.file(Data("abc".utf8), named: "a", in: folder)
        let steps = FileSteps()
        #expect(try await ImportFileReader.spy(steps).read(url, as: .backup) == Data("abc".utf8))
        #expect(steps.all == [.start, .facts, .read(maxBytes: 67_108_865, onMainThread: false), .stop])
    }

    @Test func aFileWithoutAScopeIsReadAndNoScopeIsStopped() async throws {
        let folder = try ScratchFolder()
        let url = try Self.file(Data("abc".utf8), named: "a", in: folder)
        let steps = FileSteps()
        #expect(try await ImportFileReader.spy(steps, grantsScope: false).read(url, as: .backup) == Data("abc".utf8))
        #expect(steps.all == [.start, .facts, .read(maxBytes: 67_108_865, onMainThread: false)])
    }

    @Test(arguments: [true, false])
    func aFailedReadEndsTheScopeItStarted(_ grantsScope: Bool) async throws {
        let folder = try ScratchFolder()
        let steps = FileSteps()
        let missing = folder.url.appending(path: "missing.grimoirebackup")
        let error = await #expect(throws: ImportFileProblem.self) {
            try await ImportFileReader.spy(steps, grantsScope: grantsScope).read(missing, as: .backup)
        }
        guard case .unreadable(let details) = error else {
            Issue.record("\(String(describing: error))")
            return
        }
        #expect(!details.isEmpty)
        #expect(steps.all.count { $0 == .stop } == (grantsScope ? 1 : 0))
        #expect(steps.all.last == (grantsScope ? .stop : .read(maxBytes: 67_108_865, onMainThread: false)))
    }

    @Test func aFolderIsUnreadable() async throws {
        let folder = try ScratchFolder()
        let error = await #expect(throws: ImportFileProblem.self) { try await ImportFileReader().read(folder.url, as: .backup) }
        guard case .unreadable = error else {
            Issue.record("\(String(describing: error))")
            return
        }
    }

    @Test func aFileThatIsNotDownloadedIsRefusedWithoutBeingRead() async throws {
        let folder = try ScratchFolder()
        let url = try Self.file(Data("abc".utf8), named: "a", in: folder)
        let steps = FileSteps()
        // Its size is known, and over the limit, though its contents are elsewhere.
        let reader = ImportFileReader.spy(steps, facts: .init(size: .max, isDownloaded: false))
        await #expect(throws: ImportFileProblem.notDownloaded) { try await reader.read(url, as: .backup) }
        #expect(steps.all == [.start, .facts, .stop])
    }

    @Test func aFileOnThePhoneHasItsSizeAndIsDownloaded() throws {
        let folder = try ScratchFolder()
        let url = try Self.file(Data("abc".utf8), named: "a", in: folder)
        #expect(ImportFileReader().facts(url) == .init(size: 3, isDownloaded: true))
        // A second look sees the file as it is now, not as the URL remembers it.
        try Data("abcdef".utf8).write(to: url)
        #expect(ImportFileReader().facts(url) == .init(size: 6, isDownloaded: true))
        #expect(ImportFileReader().facts(folder.url.appending(path: "missing")) == .init(size: nil, isDownloaded: true))
    }

    @Test func aCanceledReadStopsAndEndsItsScope() async throws {
        let folder = try ScratchFolder()
        let url = try Self.sparseFile(size: 67_108_864, in: folder)
        let steps = FileSteps()
        let real = ImportFileReader()
        let reader = ImportFileReader.spy(steps, contents: { url, maxBytes in
            withUnsafeCurrentTask { $0?.cancel() }
            return try real.contents(url, maxBytes)
        })
        await #expect(throws: CancellationError.self) {
            try await Task { try await reader.read(url, as: .backup) }.value
        }
        #expect(steps.all.last == .stop)
    }

    @Test func aBackupFileExportsItsFileAsABackup() async throws {
        let folder = try ScratchFolder()
        let backup = try BackupFixture.data("merge-before")
        let url = try Self.file(backup, named: "grimoire-2026-12-08.grimoirebackup", in: folder)
        let file = BackupFile(url: url)

        let provider = NSItemProvider()
        provider.register(file)
        #expect(provider.registeredTypeIdentifiers == ["app.grimoire.collection-backup"])
        #expect(provider.suggestedName?.hasPrefix("grimoire-2026-12-08") == true)
        let offered = try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<(String, Data), any Error>) in
            _ = provider.loadFileRepresentation(for: .grimoireBackup) { copy, _, error in
                continuation.resume(with: Result {
                    guard let copy else { throw error ?? CocoaError(.fileReadUnknown) }
                    return (copy.pathExtension, try Data(contentsOf: copy))
                })
            }
        }
        #expect(offered.0 == "grimoirebackup")
        #expect(offered.1 == backup)
        #expect(try Data(contentsOf: url) == backup)
    }
}
