// Reading a chosen or opened file, and offering a written backup (design, Decision 11 and Global
// Constraints, "Limits"): the size is checked before anything is read, the read is bounded
// whatever the size said, a file that is elsewhere is downloaded by coordinating the read, and
// the file's security scope ends exactly once on every path. A real download needs an iPhone:
// here a coordinated writer that holds a local file makes the real coordinator wait.
import CoreTransferable
import Foundation
import GrimoirePortability
import Synchronization
import Testing
import UniformTypeIdentifiers

@testable import Grimoire

/// Waits, without blocking the main actor, until `condition` holds. The 60 seconds only end a
/// test that would wait forever: a loaded Mac can keep a correct one waiting for many.
@MainActor
func waitAtLength(sourceLocation: SourceLocation = #_sourceLocation, _ condition: () -> Bool) async throws {
    let deadline = ContinuousClock.now + .seconds(60)
    while !condition() {
        try #require(ContinuousClock.now < deadline, "Timed out waiting for the condition", sourceLocation: sourceLocation)
        try await Task.sleep(for: .milliseconds(10))
    }
}

/// What a reader did, in order.
final class FileSteps: Sendable {
    enum Step: Equatable { case start, facts, downloading(Bool), coordinate, read(maxBytes: Int, onMainThread: Bool), stop }

    private let list = Mutex<[Step]>([])

    var all: [Step] { list.withLock { $0 } }
    var reads: Int { all.count { if case .read = $0 { true } else { false } } }

    func add(_ step: Step) { list.withLock { $0.append(step) } }
}

extension ImportFileReader {
    /// The real reader, noting its steps. The system grants a scope when `grantsScope`; `facts`,
    /// `coordinate`, and `contents` stand in for the system's when given.
    static func spy(
        _ steps: FileSteps, grantsScope: Bool = true, facts: Facts? = nil,
        coordinate: (@Sendable (URL, @escaping CoordinatedBody) async throws -> Data)? = nil,
        contents: (@Sendable (URL, Int, () -> Bool) throws -> Data)? = nil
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
            coordinate: { url, body in
                steps.add(.coordinate)
                return try await (coordinate ?? real.coordinate)(url, body)
            },
            contents: { url, maxBytes, isCanceled in
                steps.add(.read(maxBytes: maxBytes, onMainThread: Thread.isMainThread))
                return try (contents ?? real.contents)(url, maxBytes, isCanceled)
            })
    }
}

/// Another app's coordinated write, which holds a file until it is let go.
final class HoldingWriter: Sendable {
    private let gate = DispatchSemaphore(value: 0)
    private let holds = Mutex(false)

    /// Whether it still holds the file.
    var isHolding: Bool { holds.withLock { $0 } }

    /// Answers once it holds the file. Let go, it writes `data`, when given. It lets go by itself
    /// after 60 seconds.
    init(_ url: URL, writing data: Data? = nil) async {
        await withCheckedContinuation { (held: CheckedContinuation<Void, Never>) in
            DispatchQueue(label: "writer").async { [self] in
                NSFileCoordinator().coordinate(writingItemAt: url, options: [], error: nil) { url in
                    holds.withLock { $0 = true }
                    held.resume()
                    _ = gate.wait(timeout: .now() + 60)
                    if let data { try? data.write(to: url) }
                    holds.withLock { $0 = false }
                }
            }
        }
    }

    func release() { gate.signal() }
}

/// Another app that has a file open and moves it when a coordinated read asks for the file: after
/// the read began to wait, and before it is let through.
private final class MovingPresenter: NSObject, NSFilePresenter, @unchecked Sendable {
    let presentedItemURL: URL?
    let presentedItemOperationQueue = OperationQueue()
    private let newURL: URL

    init(_ url: URL, movingTo newURL: URL) {
        presentedItemURL = url
        self.newURL = newURL
        super.init()
        NSFileCoordinator.addFilePresenter(self)
    }

    func relinquishPresentedItem(toReader reader: @escaping @Sendable ((@Sendable () -> Void)?) -> Void) {
        if let url = presentedItemURL {
            let coordinator = NSFileCoordinator(filePresenter: self)
            coordinator.coordinate(writingItemAt: url, options: .forMoving, error: nil) { url in
                guard (try? FileManager.default.moveItem(at: url, to: newURL)) != nil else { return }
                coordinator.item(at: url, didMoveTo: newURL)
            }
        }
        reader(nil)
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
        #expect(steps.all == [.start, .facts, .coordinate, .read(maxBytes: kind.1 + 1, onMainThread: false), .stop])
        // The read itself stops at the bytes it is given.
        #expect(try ImportFileReader().contents(url, kind.1 + 1, { false }).count == kind.1 + 1)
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
        #expect(steps.all == [.start, .facts, .coordinate, .read(maxBytes: 67_108_865, onMainThread: false), .stop])
    }

    @Test func aFileWithoutAScopeIsReadAndNoScopeIsStopped() async throws {
        let folder = try ScratchFolder()
        let url = try Self.file(Data("abc".utf8), named: "a", in: folder)
        let steps = FileSteps()
        #expect(try await ImportFileReader.spy(steps, grantsScope: false).read(url, as: .backup) == Data("abc".utf8))
        #expect(steps.all == [.start, .facts, .coordinate, .read(maxBytes: 67_108_865, onMainThread: false)])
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
        #expect(steps.all.last == (grantsScope ? .stop : .facts))
    }

    @Test func aFolderIsUnreadable() async throws {
        let folder = try ScratchFolder()
        let error = await #expect(throws: ImportFileProblem.self) { try await ImportFileReader().read(folder.url, as: .backup) }
        guard case .unreadable = error else {
            Issue.record("\(String(describing: error))")
            return
        }
    }

    // MARK: Files that are elsewhere

    private static let elsewhere = ImportFileReader.Facts(size: 3, isDownloaded: false)

    @Test func aFileThatIsNotDownloadedIsDownloadedAndThenRead() async throws {
        let folder = try ScratchFolder()
        let url = try Self.file(Data("abc".utf8), named: "a", in: folder)
        let steps = FileSteps()
        let data = try await ImportFileReader.spy(steps, facts: Self.elsewhere)
            .read(url, as: .backup) { steps.add(.downloading($0)) }
        #expect(data == Data("abc".utf8))
        #expect(
            steps.all == [
                .start, .facts, .downloading(true), .coordinate, .read(maxBytes: 67_108_865, onMainThread: false),
                .downloading(false), .stop,
            ])
    }

    @Test func aFileOnThePhoneIsNeverSaidToDownload() async throws {
        let folder = try ScratchFolder()
        let url = try Self.file(Data("abc".utf8), named: "a", in: folder)
        let steps = FileSteps()
        _ = try await ImportFileReader.spy(steps).read(url, as: .backup) { steps.add(.downloading($0)) }
        #expect(!steps.all.contains(.downloading(true)))
    }

    @Test func aFileOverItsLimitIsNotDownloaded() async throws {
        let folder = try ScratchFolder()
        let url = try Self.file(Data("abc".utf8), named: "a", in: folder)
        let steps = FileSteps()
        await #expect(throws: ImportFileProblem.tooLarge) {
            try await ImportFileReader.spy(steps, facts: .init(size: 67_108_865, isDownloaded: false))
                .read(url, as: .backup) { steps.add(.downloading($0)) }
        }
        #expect(steps.all == [.start, .facts, .stop])
    }

    @Test(arguments: [true, false])
    func aFailedDownloadIsNotAnUnreadableFile(_ isDownloaded: Bool) async throws {
        let folder = try ScratchFolder()
        let url = try Self.file(Data("abc".utf8), named: "a", in: folder)
        let steps = FileSteps()
        let reader = ImportFileReader.spy(
            steps, facts: .init(size: 3, isDownloaded: isDownloaded),
            coordinate: { _, _ in throw URLError(.notConnectedToInternet) })
        let error = await #expect(throws: ImportFileProblem.self) { try await reader.read(url, as: .backup) }
        switch error {
        case .downloadFailed(let details): #expect(!isDownloaded && !details.isEmpty)
        case .unreadable(let details): #expect(isDownloaded && !details.isEmpty)
        default: Issue.record("\(String(describing: error))")
        }
        #expect(steps.reads == 0)
        #expect(steps.all.count { $0 == .stop } == 1)
    }

    // MARK: The real coordinator

    @Test func aReadWaitsForAWriterAndSeesWhatItWrote() async throws {
        let folder = try ScratchFolder()
        let url = try Self.file(Data("abc".utf8), named: "a", in: folder)
        let writer = await HoldingWriter(url, writing: Data("abcdef".utf8))
        let steps = FileSteps()
        let read = Task { try await ImportFileReader.spy(steps).read(url, as: .backup) }
        try await waitAtLength { steps.all.contains(.coordinate) }
        #expect(steps.all == [.start, .facts, .coordinate])  // waiting, with its scope open
        writer.release()
        #expect(try await read.value == Data("abcdef".utf8))
        #expect(steps.all.last == .stop)
    }

    @Test func aFileMovedDuringTheWaitIsReadWhereItIsNow() async throws {
        let folder = try ScratchFolder()
        let url = try Self.file(Data("abc".utf8), named: "a", in: folder)
        let presenter = MovingPresenter(url, movingTo: folder.url.appending(path: "b"))
        defer { NSFileCoordinator.removeFilePresenter(presenter) }
        #expect(try await ImportFileReader().read(url, as: .backup) == Data("abc".utf8))
        #expect(!FileManager.default.fileExists(atPath: url.path))
    }

    @Test func aCanceledWaitEndsAtOnceThoughTheFileIsStillHeld() async throws {
        let folder = try ScratchFolder()
        let url = try Self.file(Data("abc".utf8), named: "a", in: folder)
        let writer = await HoldingWriter(url)
        defer { writer.release() }
        let steps = FileSteps()
        let read = Task { try await ImportFileReader.spy(steps, facts: Self.elsewhere).read(url, as: .backup) }
        try await waitAtLength { steps.all.contains(.coordinate) }
        #expect(steps.all == [.start, .facts, .coordinate])

        read.cancel()
        await #expect(throws: CancellationError.self) { try await read.value }
        #expect(writer.isHolding)
        #expect(steps.reads == 0)
        #expect(steps.all.count { $0 == .stop } == 1)
        #expect(try Data(contentsOf: url) == Data("abc".utf8))
    }

    @Test func aReadCanceledBeforeItStartsDoesNotWait() async throws {
        let folder = try ScratchFolder()
        let url = try Self.file(Data("abc".utf8), named: "a", in: folder)
        let writer = await HoldingWriter(url)
        defer { writer.release() }
        let steps = FileSteps()
        let read = Task {
            withUnsafeCurrentTask { $0?.cancel() }
            return try await ImportFileReader.spy(steps).read(url, as: .backup)
        }
        await #expect(throws: CancellationError.self) { try await read.value }
        #expect(writer.isHolding)
        #expect(steps.reads == 0)
        #expect(steps.all.last == .stop)
    }

    @Test func waitingReadsBlockNoThreadOfTheConcurrencyPool() async throws {
        let folder = try ScratchFolder()
        let url = try Self.file(Data("abc".utf8), named: "a", in: folder)
        let writer = await HoldingWriter(url)
        let steps = FileSteps()
        let count = 4 * ProcessInfo.processInfo.activeProcessorCount
        let reads = (0..<count).map { _ in Task { try await ImportFileReader.spy(steps).read(url, as: .backup) } }
        // Every read gets as far as waiting, which it could not if the ones before it held the
        // pool's threads.
        try await waitAtLength { steps.all.count { $0 == .coordinate } >= count }
        #expect(steps.all.count { $0 == .coordinate } == count)
        #expect(steps.reads == 0)
        writer.release()
        for read in reads { #expect(try await read.value == Data("abc".utf8)) }
    }

    /// A test cannot make such a file, so this checks what is made of the system's answers.
    @Test func aFileWhoseContentsAreElsewhereIsNotDownloaded() {
        let dataless = UInt32(SF_DATALESS)
        let hidden = UInt32(UF_HIDDEN)
        #expect(ImportFileReader.Facts(size: 3, flags: hidden, status: nil) == .init(size: 3, isDownloaded: true))
        #expect(ImportFileReader.Facts(size: 3, flags: hidden | dataless, status: nil) == .init(size: 3, isDownloaded: false))
        #expect(ImportFileReader.Facts(size: 3, flags: dataless, status: .current) == .init(size: 3, isDownloaded: false))
        #expect(ImportFileReader.Facts(size: 3, flags: 0, status: .notDownloaded) == .init(size: 3, isDownloaded: false))
        #expect(ImportFileReader.Facts(size: 3, flags: 0, status: .downloaded) == .init(size: 3, isDownloaded: true))
        #expect(ImportFileReader.Facts(size: nil, flags: 0, status: .notDownloaded) == .init(size: nil, isDownloaded: false))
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

    @Test func aReadThatIsCanceledHalfwayStops() async throws {
        let folder = try ScratchFolder()
        let url = try Self.sparseFile(size: 67_108_864, in: folder)
        let steps = FileSteps()
        let real = ImportFileReader()
        let reader = ImportFileReader.spy(steps, contents: { url, maxBytes, isCanceled in
            let deadline = Date.now + 60
            while !isCanceled(), Date.now < deadline { usleep(1_000) }
            #expect(throws: CancellationError.self) { try real.contents(url, maxBytes, isCanceled) }
            throw CancellationError()
        })
        let read = Task { try await reader.read(url, as: .backup) }
        try await waitAtLength { steps.reads > 0 }
        read.cancel()
        await #expect(throws: CancellationError.self) { try await read.value }
        #expect(steps.all.last == .stop)
        #expect(steps.all.count { $0 == .stop } == 1)
    }

    @Test func aReadCanceledAsItEndsAnswersNoData() async throws {
        let folder = try ScratchFolder()
        let url = try Self.file(Data("abc".utf8), named: "a", in: folder)
        let steps = FileSteps()
        let reader = ImportFileReader.spy(steps, coordinate: { url, body in
            defer { withUnsafeCurrentTask { $0?.cancel() } }
            return try body(url) { false }
        })
        await #expect(throws: CancellationError.self) { try await Task { try await reader.read(url, as: .backup) }.value }
        #expect(steps.reads == 1)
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
