// The card image cache (change add-ios-catalog-and-collection, Decision 6): files named by the
// URL's SHA-256, a size cap trimmed by oldest access, a touch on read after an hour, failed
// images remembered for 10 minutes, and at most 4 downloads at once. Every request goes to a
// stub transport, every file to a temporary folder, and every time comes from a test clock.
import CryptoKit
import Foundation
import Synchronization
import Testing
@testable import GrimoireData

struct CardImageCacheTests {
    /// A clock that moves only when told to.
    private final class Clock: Sendable {
        private let current = Mutex(Date(timeIntervalSince1970: 1_800_000_000))
        func now() -> Date { current.withLock { $0 } }
        func advance(_ seconds: TimeInterval) { current.withLock { $0 += seconds } }
    }

    /// Answers every request with the given status and body (or error) and keeps the requests.
    private final class StubTransport: ScryfallTransport {
        private let sent = Mutex<[URLRequest]>([])
        private let answer: Mutex<@Sendable (URLRequest) throws -> (Int, Data)>

        init(answer: @escaping @Sendable (URLRequest) throws -> (Int, Data) = { _ in (200, CardImageCacheTests.jpeg(100)) }) {
            self.answer = Mutex(answer)
        }

        var requests: [URLRequest] { sent.withLock { $0 } }

        func answer(_ newAnswer: @escaping @Sendable (URLRequest) throws -> (Int, Data)) {
            answer.withLock { $0 = newAnswer }
        }

        func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
            sent.withLock { $0.append(request) }
            let (status, body) = try answer.withLock { $0 }(request)
            return (body, HTTPURLResponse(url: request.url!, statusCode: status, httpVersion: nil, headerFields: nil)!)
        }
    }

    /// Counts the calls in flight. Each call holds until more than 4 are in flight, every
    /// expected call has started, or 200 ms pass, so a cache that let a fifth through would show it.
    private final class CountingTransport: ScryfallTransport {
        private struct Counts { var current = 0, most = 0, total = 0 }
        private let counts = Mutex(Counts())
        var most: Int { counts.withLock { $0.most } }
        var total: Int { counts.withLock { $0.total } }
        let expected: Int
        init(expected: Int) { self.expected = expected }

        func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
            counts.withLock { c in
                c.current += 1
                c.total += 1
                c.most = max(c.most, c.current)
            }
            let deadline = ContinuousClock.now + .milliseconds(200)
            while counts.withLock({ $0.current <= 4 && $0.total < expected }), ContinuousClock.now < deadline {
                try await Task.sleep(for: .milliseconds(5))
            }
            counts.withLock { $0.current -= 1 }
            return (CardImageCacheTests.jpeg(10), HTTPURLResponse(url: request.url!, statusCode: 200, httpVersion: nil, headerFields: nil)!)
        }
    }

    /// Holds every call until the test releases it, answering a 100-byte JPEG.
    private final class GatedTransport: ScryfallTransport {
        private struct Held { let url: URL; let gate: CheckedContinuation<Void, Never> }
        private let held = Mutex<[Held]>([])
        private let sent = Mutex<[URL]>([])
        var requests: [URL] { sent.withLock { $0 } }
        var heldCount: Int { held.withLock { $0.count } }

        func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
            let url = request.url!
            sent.withLock { $0.append(url) }
            await withCheckedContinuation { gate in held.withLock { $0.append(Held(url: url, gate: gate)) } }
            return (CardImageCacheTests.jpeg(100), HTTPURLResponse(url: url, statusCode: 200, httpVersion: nil, headerFields: nil)!)
        }

        /// Lets every held call for `url` (or every held call) answer.
        func release(_ url: URL? = nil) {
            let gates = held.withLock { list in
                let chosen = list.filter { url == nil || $0.url == url }
                list.removeAll { url == nil || $0.url == url }
                return chosen.map(\.gate)
            }
            gates.forEach { $0.resume() }
        }
    }

    /// Waits (up to 2 s) until the condition holds.
    private static func until(_ condition: () async -> Bool) async throws {
        let deadline = ContinuousClock.now + .seconds(2)
        while !(await condition()) {
            try #require(ContinuousClock.now < deadline, "condition not met in time")
            try await Task.sleep(for: .milliseconds(2))
        }
    }

    static func jpeg(_ count: Int, fill: UInt8 = 0x2a) -> Data {
        Data([0xFF, 0xD8, 0xFF, 0xE0]) + Data(repeating: fill, count: count - 4)
    }

    static func png(_ count: Int) -> Data {
        Data([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) + Data(repeating: 0x11, count: count - 8)
    }

    private static func image(_ n: Int, query: String = "1562") -> URL {
        URL(string: "https://cards.scryfall.io/normal/front/0/0/\(n).jpg?\(query)")!
    }

    private static func fileName(_ url: URL) -> String {
        SHA256.hash(data: Data(url.absoluteString.utf8)).map { String(format: "%02x", $0) }.joined() + ".jpg"
    }

    private static func modified(_ file: URL) throws -> Date {
        try #require(try FileManager.default.attributesOfItem(atPath: file.path)[.modificationDate] as? Date)
    }

    private static func folderSum(_ folder: URL) throws -> Int64 {
        try FileManager.default.contentsOfDirectory(atPath: folder.path).reduce(Int64(0)) { sum, name in
            let size = try FileManager.default.attributesOfItem(atPath: folder.appending(path: name).path)[.size] as? NSNumber
            return sum + (size?.int64Value ?? 0)
        }
    }

    private struct Harness {
        let folder: TemporaryFolder
        let clock = Clock()
        let transport: StubTransport
        let cache: CardImageCache

        init(capBytes: Int64 = 314_572_800, trimToBytes: Int64 = 251_658_240,
             answer: @escaping @Sendable (URLRequest) throws -> (Int, Data) = { _ in (200, CardImageCacheTests.jpeg(100)) }) throws {
            folder = try TemporaryFolder()
            transport = StubTransport(answer: answer)
            let clock = clock
            cache = CardImageCache(directory: folder.url, capBytes: capBytes, trimToBytes: trimToBytes,
                                   transport: transport, appVersion: "1.2.3", now: { clock.now() })
        }

        func file(_ url: URL) -> URL { folder.url.appending(path: CardImageCacheTests.fileName(url)) }
    }

    @Test func aFirstReadDownloadsOnceWithTheUserAgentAndStoresAFileNamedByTheURLsHash() async throws {
        let h = try Harness()
        let url = Self.image(1)
        let data = await h.cache.data(for: url)
        #expect(data == Self.jpeg(100))
        let request = try #require(h.transport.requests.first)
        #expect(h.transport.requests.count == 1)
        #expect(request.url == url)
        #expect(request.httpMethod == "GET")
        #expect(request.value(forHTTPHeaderField: "User-Agent") == "Grimoire-iOS/1.2.3")
        #expect(request.value(forHTTPHeaderField: "Accept") == nil)
        #expect(request.timeoutInterval == 30)
        #expect(try h.folder.fileNames() == [Self.fileName(url)])
        #expect(try Data(contentsOf: h.file(url)) == Self.jpeg(100))
        #expect(try Self.modified(h.file(url)) == h.clock.now())
    }

    @Test func aURLThatIsNotHTTPSOnCardsScryfallIOIsNeverRequested() async throws {
        let h = try Harness()
        for text in [
            "http://cards.scryfall.io/normal/front/0/0/1.jpg?1562",
            "https://images.example.test/normal/front/0/0/1.jpg?1562",
            "https://cards.scryfall.io.example.test/normal/front/0/0/1.jpg",
            "file:///normal/front/0/0/1.jpg",
        ] {
            #expect(await h.cache.data(for: try #require(URL(string: text))) == nil)
        }
        #expect(h.transport.requests.isEmpty)
        #expect(try h.folder.fileNames().isEmpty)
    }

    @Test func aSecondReadComesFromTheFileWithNoRequest() async throws {
        let h = try Harness()
        let url = Self.image(1)
        _ = await h.cache.data(for: url)
        #expect(await h.cache.data(for: url) == Self.jpeg(100))
        #expect(h.transport.requests.count == 1)
    }

    @Test func twoURLsDifferingOnlyInTheirQueryAreTwoFiles() async throws {
        let h = try Harness()
        let older = Self.image(1, query: "1562")
        let newer = Self.image(1, query: "1700")
        _ = await h.cache.data(for: older)
        _ = await h.cache.data(for: newer)
        #expect(h.transport.requests.count == 2)
        #expect(try h.folder.fileNames() == [Self.fileName(older), Self.fileName(newer)].sorted())
    }

    @Test func aURLWithoutAnExtensionGivesAFileWithoutOne() async throws {
        let h = try Harness()
        let url = URL(string: "https://cards.scryfall.io/normal/front/0/0/plain")!
        _ = await h.cache.data(for: url)
        let hex = SHA256.hash(data: Data(url.absoluteString.utf8)).map { String(format: "%02x", $0) }.joined()
        #expect(try h.folder.fileNames() == [hex])
    }

    @Test func aWritePastTheCapDeletesTheOldestAccessFilesDownToTheTrimAndKeepsTheNewest() async throws {
        let h = try Harness(capBytes: 1_000, trimToBytes: 800, answer: { _ in (200, CardImageCacheTests.jpeg(300)) })
        let (a, b, c, d) = (Self.image(1), Self.image(2), Self.image(3), Self.image(4))
        for url in [a, b, c] {
            _ = await h.cache.data(for: url)
            h.clock.advance(1)
        }
        #expect(await h.cache.totalBytes() == 900)
        // Two hours on, a read of `a` makes it the most recently used of the three.
        h.clock.advance(7_200)
        _ = await h.cache.data(for: a)
        h.clock.advance(1)
        _ = await h.cache.data(for: d)
        // 1,200 bytes passes the cap: `b` then `c` go (900, then 600, at most 800).
        #expect(try h.folder.fileNames() == [Self.fileName(a), Self.fileName(d)].sorted())
        #expect(await h.cache.totalBytes() == 600)
        #expect(h.transport.requests.count == 4)
    }

    @Test func theImageJustWrittenIsKeptEvenWhenItAlonePassesTheCap() async throws {
        let h = try Harness(capBytes: 1_000, trimToBytes: 800, answer: { _ in (200, CardImageCacheTests.jpeg(300)) })
        _ = await h.cache.data(for: Self.image(1))
        h.clock.advance(1)
        h.transport.answer { _ in (200, CardImageCacheTests.jpeg(1_200)) }
        let big = Self.image(2)
        #expect(await h.cache.data(for: big) == Self.jpeg(1_200))
        #expect(try h.folder.fileNames() == [Self.fileName(big)])
        #expect(await h.cache.totalBytes() == 1_200)
    }

    @Test func theJustWrittenFileIsKeptEvenWhenTheClockWentBack() async throws {
        let h = try Harness(capBytes: 1_000, trimToBytes: 800, answer: { _ in (200, CardImageCacheTests.jpeg(400)) })
        let (a, b, c) = (Self.image(1), Self.image(2), Self.image(3))
        _ = await h.cache.data(for: a)
        h.clock.advance(10)
        _ = await h.cache.data(for: b)
        h.clock.advance(-60)
        _ = await h.cache.data(for: c)
        // `c` carries the oldest date but was just written, so `a` goes (800 bytes remain).
        #expect(try h.folder.fileNames() == [Self.fileName(b), Self.fileName(c)].sorted())
    }

    @Test func aReadTouchesAFileOverAnHourOldAndNotOneTouchedAMinuteAgo() async throws {
        let h = try Harness()
        let url = Self.image(1)
        let written = h.clock.now()
        _ = await h.cache.data(for: url)
        h.clock.advance(60)
        _ = await h.cache.data(for: url)
        #expect(try Self.modified(h.file(url)) == written)
        h.clock.advance(3_600)
        _ = await h.cache.data(for: url)
        #expect(try Self.modified(h.file(url)) == h.clock.now())
        let touched = h.clock.now()
        h.clock.advance(3_601)
        _ = await h.cache.cachedData(for: url)
        #expect(try Self.modified(h.file(url)) == h.clock.now())
        #expect(touched < h.clock.now())
        #expect(h.transport.requests.count == 1)
    }

    @Test func a404ReturnsNilAndIsNotRequestedAgainWithinTenMinutesButIsAfter() async throws {
        let h = try Harness(answer: { _ in (404, Data("{\"object\":\"error\"}".utf8)) })
        let url = Self.image(1)
        #expect(await h.cache.data(for: url) == nil)
        h.clock.advance(599)
        #expect(await h.cache.data(for: url) == nil)
        #expect(h.transport.requests.count == 1)
        h.clock.advance(2)
        h.transport.answer { _ in (200, CardImageCacheTests.jpeg(100)) }
        #expect(await h.cache.data(for: url) == Self.jpeg(100))
        #expect(h.transport.requests.count == 2)
        #expect(try h.folder.fileNames() == [Self.fileName(url)])
    }

    @Test func aBodyThatIsNotAnImageIsNotStoredAndIsRememberedForTenMinutes() async throws {
        let h = try Harness(answer: { _ in (200, Data("<html>not an image</html>".utf8)) })
        let url = Self.image(1)
        #expect(await h.cache.data(for: url) == nil)
        #expect(await h.cache.data(for: url) == nil)
        #expect(h.transport.requests.count == 1)
        #expect(try h.folder.fileNames().isEmpty)
        h.clock.advance(601)
        _ = await h.cache.data(for: url)
        #expect(h.transport.requests.count == 2)
    }

    @Test func aPNGBodyIsAnImage() async throws {
        let h = try Harness(answer: { _ in (200, CardImageCacheTests.png(50)) })
        #expect(await h.cache.data(for: Self.image(1)) == Self.png(50))
        #expect(try h.folder.fileNames().count == 1)
    }

    @Test func aServerErrorIsNotRemembered() async throws {
        let h = try Harness(answer: { _ in (503, Data()) })
        let url = Self.image(1)
        #expect(await h.cache.data(for: url) == nil)
        #expect(await h.cache.data(for: url) == nil)
        #expect(h.transport.requests.count == 2)
        #expect(try h.folder.fileNames().isEmpty)
    }

    @Test func aConnectionErrorIsNotRemembered() async throws {
        let h = try Harness(answer: { _ in throw URLError(.notConnectedToInternet) })
        let url = Self.image(1)
        #expect(await h.cache.data(for: url) == nil)
        #expect(await h.cache.data(for: url) == nil)
        #expect(h.transport.requests.count == 2)
    }

    @Test func atMostFourDownloadsRunAtOnce() async throws {
        let folder = try TemporaryFolder()
        let transport = CountingTransport(expected: 12)
        let cache = CardImageCache(directory: folder.url, transport: transport, appVersion: "1.2.3")
        await withTaskGroup(of: Void.self) { group in
            for n in 1...12 {
                group.addTask { _ = await cache.data(for: Self.image(n)) }
            }
        }
        #expect(transport.total == 12)
        #expect(transport.most == 4)
        #expect(try folder.fileNames().count == 12)
    }

    @Test func twoConcurrentReadsOfOneURLCountItsFileOnce() async throws {
        let folder = try TemporaryFolder()
        let transport = GatedTransport()
        let cache = CardImageCache(directory: folder.url, transport: transport, appVersion: "1.2.3")
        let url = Self.image(1)
        let first = Task { await cache.data(for: url) }
        let second = Task { await cache.data(for: url) }
        try await Self.until { transport.heldCount == 2 }
        transport.release()
        #expect(await first.value == Self.jpeg(100))
        #expect(await second.value == Self.jpeg(100))
        #expect(transport.requests == [url, url])
        // The second write replaces the first file, so its size counts once.
        #expect(await cache.totalBytes() == 100)
        #expect(try folder.fileNames().count == 1)
    }

    @Test func aCallQueuedForASlotReadsTheFileAnEarlierCallStored() async throws {
        let folder = try TemporaryFolder()
        let transport = GatedTransport()
        let cache = CardImageCache(directory: folder.url, transport: transport, appVersion: "1.2.3")
        let urls = (1...4).map { Self.image($0) }
        let fetches = urls.map { url in Task { await cache.data(for: url) } }
        try await Self.until { transport.heldCount == 4 }
        let queuedDone = Mutex(false)
        let queued = Task {
            defer { queuedDone.withLock { $0 = true } }
            return await cache.data(for: urls[0])
        }
        try await Self.until { await cache.waitingForSlotCount == 1 }
        transport.release(urls[0])
        #expect(await fetches[0].value == Self.jpeg(100))
        // The queued call either reads the stored file or sends a fifth request (held).
        try await Self.until { queuedDone.withLock { $0 } || transport.requests.count == 5 }
        #expect(transport.requests.count == 4)
        transport.release()
        #expect(await queued.value == Self.jpeg(100))
        for fetch in fetches { _ = await fetch.value }
        #expect(transport.requests.count == 4)
    }

    @Test func cachedDataNeverRequests() async throws {
        let h = try Harness()
        let url = Self.image(1)
        #expect(await h.cache.cachedData(for: url) == nil)
        #expect(h.transport.requests.isEmpty)
        _ = await h.cache.data(for: url)
        #expect(await h.cache.cachedData(for: url) == Self.jpeg(100))
        #expect(h.transport.requests.count == 1)
    }

    @Test func totalBytesAfterRelaunchEqualsTheFoldersSum() async throws {
        let h = try Harness()
        for n in 1...3 { _ = await h.cache.data(for: Self.image(n)) }
        h.transport.answer { _ in (200, CardImageCacheTests.jpeg(250)) }
        _ = await h.cache.data(for: Self.image(4))
        let relaunched = CardImageCache(directory: h.folder.url, transport: h.transport, appVersion: "1.2.3")
        #expect(try Self.folderSum(h.folder.url) == 550)
        #expect(await relaunched.totalBytes() == 550)
    }

    @Test func clearReturnsTheBytesRemovedAndLeavesAnEmptyFolder() async throws {
        let h = try Harness()
        for n in 1...3 { _ = await h.cache.data(for: Self.image(n)) }
        #expect(await h.cache.clear() == 300)
        var isDirectory: ObjCBool = false
        #expect(FileManager.default.fileExists(atPath: h.folder.url.path, isDirectory: &isDirectory))
        #expect(isDirectory.boolValue)
        #expect(try h.folder.fileNames().isEmpty)
        #expect(await h.cache.totalBytes() == 0)
        _ = await h.cache.data(for: Self.image(1))
        #expect(h.transport.requests.count == 4)
        #expect(await h.cache.totalBytes() == 100)
    }

    @Test func theDefaultFolderIsGrimoireCardImagesUnderCaches() async throws {
        let caches = try TemporaryFolder()
        let cache = try CardImageCache.open(cachesDirectory: caches.url, transport: StubTransport(), appVersion: "1.2.3")
        let expected = caches.url.appending(path: "Grimoire/CardImages", directoryHint: .isDirectory)
        #expect(cache.directory.standardizedFileURL == expected.standardizedFileURL)
        var isDirectory: ObjCBool = false
        #expect(FileManager.default.fileExists(atPath: expected.path, isDirectory: &isDirectory))
        #expect(isDirectory.boolValue)
    }
}
