// Card images on disk (change add-ios-catalog-and-collection, Decision 6): one file per image
// URL, named by the URL's SHA-256 and kept under a size cap by deleting the least recently
// used files. Access is the file's modification date, touched on a read when over an hour
// old. A 404 or a body that is not an image is remembered for 10 minutes in memory; server
// and connection errors are not, so the next view tries again. The decoded in-memory image
// cache belongs to the app's image view, not here.
import CryptoKit
import Foundation

public actor CardImageCache {
    static let maxDownloads = 4
    static let timeout: TimeInterval = 30
    static let touchAfter: TimeInterval = 3_600
    static let failureMemory: TimeInterval = 600

    nonisolated let directory: URL
    private let capBytes: Int64
    private let trimToBytes: Int64
    private let transport: any ScryfallTransport
    private let userAgent: String
    private let now: @Sendable () -> Date

    /// The folder's total, listed on first use and then kept in step with writes and deletes.
    private var knownTotal: Int64?
    /// When each URL that answered 404 or a non-image body failed.
    private var failures: [URL: Date] = [:]
    private var activeDownloads = 0
    private var waiting: [CheckedContinuation<Void, Never>] = []
    /// The calls queued for a download slot (tests read it to know a call is queued).
    var waitingForSlotCount: Int { waiting.count }

    /// The cache in `Library/Caches/Grimoire/CardImages/`, created when missing.
    public static func openDefault(transport: any ScryfallTransport, appVersion: String) throws -> CardImageCache {
        let caches = try FileManager.default.url(
            for: .cachesDirectory, in: .userDomainMask, appropriateFor: nil, create: true)
        return try open(cachesDirectory: caches, transport: transport, appVersion: appVersion)
    }

    /// The cache in `Grimoire/CardImages/` under the given caches folder, created when missing.
    static func open(cachesDirectory: URL, transport: any ScryfallTransport, appVersion: String) throws -> CardImageCache {
        let directory = cachesDirectory.appending(path: "Grimoire/CardImages", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        return CardImageCache(directory: directory, transport: transport, appVersion: appVersion)
    }

    public init(directory: URL, capBytes: Int64 = 314_572_800, trimToBytes: Int64 = 251_658_240,
                transport: any ScryfallTransport, appVersion: String,
                now: @escaping @Sendable () -> Date = { Date() }) {
        self.directory = directory
        self.capBytes = capBytes
        self.trimToBytes = trimToBytes
        self.transport = transport
        self.userAgent = "Grimoire-iOS/\(appVersion)"
        self.now = now
    }

    /// The image from the cache, else downloaded and stored; nil when it cannot be had now,
    /// and at once, with no request, for a URL that is not `https` on `cards.scryfall.io`.
    public func data(for url: URL) async -> Data? {
        guard Self.isScryfallImage(url) else { return nil }
        if let data = cachedData(for: url) { return data }
        if isRememberedFailure(url) { return nil }

        await acquireDownloadSlot()
        defer { releaseDownloadSlot() }
        // Another call may have stored or failed this image while this one waited.
        if let data = cachedData(for: url) { return data }
        if isRememberedFailure(url) || Task.isCancelled { return nil }

        var request = URLRequest(url: url, timeoutInterval: Self.timeout)
        request.httpMethod = "GET"
        request.setValue(userAgent, forHTTPHeaderField: "User-Agent")
        guard let (body, response) = try? await transport.send(request) else { return nil }

        if response.statusCode == 404 {
            remember(url)
            return nil
        }
        guard (200..<300).contains(response.statusCode) else { return nil }
        guard Self.isImage(body) else {
            remember(url)
            return nil
        }
        store(body, at: file(for: url))
        return body
    }

    /// The image from the cache, or nil; never downloads.
    public func cachedData(for url: URL) -> Data? {
        let file = file(for: url)
        guard let data = try? Data(contentsOf: file) else { return nil }
        let current = now()
        if let modified = try? FileManager.default.attributesOfItem(atPath: file.path)[.modificationDate] as? Date,
           current.timeIntervalSince(modified) > Self.touchAfter {
            try? FileManager.default.setAttributes([.modificationDate: current], ofItemAtPath: file.path)
        }
        return data
    }

    /// The bytes the cache's files hold.
    public func totalBytes() -> Int64 {
        if let knownTotal { return knownTotal }
        let total = listFiles().reduce(0) { $0 + $1.size }
        knownTotal = total
        return total
    }

    /// Deletes every cached file, keeping the folder, and answers the bytes removed.
    public func clear() -> Int64 {
        var removed: Int64 = 0
        var kept: Int64 = 0
        for entry in listFiles() {
            if (try? FileManager.default.removeItem(at: entry.url)) != nil {
                removed += entry.size
            } else {
                kept += entry.size
            }
        }
        knownTotal = kept
        return removed
    }

    // MARK: - Files

    /// The SHA-256 hex of the full URL, plus the URL's extension when it has one.
    func file(for url: URL) -> URL {
        let hex = SHA256.hash(data: Data(url.absoluteString.utf8)).map { String(format: "%02x", $0) }.joined()
        let ext = url.pathExtension
        return directory.appending(path: ext.isEmpty ? hex : "\(hex).\(ext)", directoryHint: .notDirectory)
    }

    private func store(_ data: Data, at file: URL) {
        let manager = FileManager.default
        var total = totalBytes()
        if let old = (try? manager.attributesOfItem(atPath: file.path)[.size] as? NSNumber)?.int64Value {
            total -= old
        }
        do {
            try manager.createDirectory(at: directory, withIntermediateDirectories: true)
            try data.write(to: file, options: .atomic)
            try manager.setAttributes([.modificationDate: now()], ofItemAtPath: file.path)
        } catch {
            try? manager.removeItem(at: file)
            knownTotal = total
            return
        }
        knownTotal = total + Int64(data.count)
        if total + Int64(data.count) > capBytes { trim(keeping: file) }
    }

    /// Deletes files oldest access first, never `kept`, until at most the trim size remains.
    private func trim(keeping kept: URL) {
        let entries = listFiles()
        var total = entries.reduce(0) { $0 + $1.size }
        let keptName = kept.lastPathComponent
        let candidates = entries
            .filter { $0.url.lastPathComponent != keptName }
            .sorted { ($0.modified, $0.url.lastPathComponent) < ($1.modified, $1.url.lastPathComponent) }
        for entry in candidates where total > trimToBytes {
            if (try? FileManager.default.removeItem(at: entry.url)) != nil {
                total -= entry.size
            }
        }
        knownTotal = total
    }

    private struct Entry {
        let url: URL
        let size: Int64
        let modified: Date
    }

    private func listFiles() -> [Entry] {
        let keys: [URLResourceKey] = [.isRegularFileKey, .fileSizeKey, .contentModificationDateKey]
        let urls = (try? FileManager.default.contentsOfDirectory(
            at: directory, includingPropertiesForKeys: keys, options: [.skipsHiddenFiles])) ?? []
        return urls.compactMap { url in
            guard let values = try? url.resourceValues(forKeys: Set(keys)), values.isRegularFile == true else { return nil }
            return Entry(url: url, size: Int64(values.fileSize ?? 0), modified: values.contentModificationDate ?? .distantPast)
        }
    }

    // MARK: - Failures

    private func isRememberedFailure(_ url: URL) -> Bool {
        guard let failed = failures[url] else { return false }
        if now().timeIntervalSince(failed) < Self.failureMemory { return true }
        failures[url] = nil
        return false
    }

    private func remember(_ url: URL) {
        let current = now()
        failures = failures.filter { current.timeIntervalSince($0.value) < Self.failureMemory }
        failures[url] = current
    }

    /// Whether `url` is `https` on `cards.scryfall.io`, the one host card images come from.
    static func isScryfallImage(_ url: URL) -> Bool {
        url.scheme == "https" && url.host() == "cards.scryfall.io"
    }

    /// A JPEG or PNG signature at the start of the body.
    static func isImage(_ data: Data) -> Bool {
        data.starts(with: [0xFF, 0xD8, 0xFF]) || data.starts(with: [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])
    }

    // MARK: - Download slots

    private func acquireDownloadSlot() async {
        if activeDownloads < Self.maxDownloads {
            activeDownloads += 1
            return
        }
        // A task cancelled while queued still waits for its slot; it then returns nil unsent.
        await withCheckedContinuation { waiting.append($0) }
    }

    /// Hands the slot to the next waiter, or frees it.
    private func releaseDownloadSlot() {
        if waiting.isEmpty {
            activeDownloads -= 1
        } else {
            waiting.removeFirst().resume()
        }
    }
}
