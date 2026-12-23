import Foundation
import Synchronization

enum TemporaryFolder {
    static func make() throws -> URL {
        let url = FileManager.default.temporaryDirectory.appending(path: "GrimoirePortabilityTests-\(UUID())", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        return url
    }

    /// Runs `body` with a new folder, then removes it.
    static func use(_ body: (URL) throws -> Void) throws {
        let url = try make()
        defer { try? FileManager.default.removeItem(at: url) }
        try body(url)
    }

    static func use(_ body: (URL) async throws -> Void) async throws {
        let url = try make()
        defer { try? FileManager.default.removeItem(at: url) }
        try await body(url)
    }
}

/// What a callback was given, in order.
final class Recorder<Value: Sendable>: Sendable {
    private let recorded = Mutex<[Value]>([])
    var values: [Value] { recorded.withLock { $0 } }
    func append(_ value: Value) { recorded.withLock { $0.append(value) } }
}
