// Writes backup format version 1 as the web's writer does: the same layout, member order, and
// escaping (design, Decision 4). Every value is written as the copy holds it.
import Foundation
import GrimoireData
import System

/// What the writer is about to do to its file.
enum BackupFileStep: Sendable, Equatable { case create, write, synchronize, close }

public enum BackupWriter {
    static let copiesPerWrite = 1_000
    static let copiesPerReport = 500

    /// The backup's bytes, the copies in id order whatever order they come in.
    public static func encode(_ copies: [Copy], exportedAt: Date, source: String, account: UUID?) -> Data {
        var bytes = opening(exportedAt: exportedAt, source: source, account: account)
        for (index, copy) in ordered(copies).enumerated() {
            append(copy, isFirst: index == 0, to: &bytes)
        }
        appendClosing(hasCopies: !copies.isEmpty, to: &bytes)
        return Data(bytes)
    }

    /// Writes `encode`'s bytes to a new file at `url`, reporting the copies done every 500. Throws
    /// when a file is already there, leaving it alone; any other failure leaves no file.
    public static func write(
        _ copies: [Copy], exportedAt: Date, source: String, account: UUID?, to url: URL,
        progress: (@Sendable (Int) -> Void)?
    ) throws {
        try write(to: url, exportedAt: exportedAt, source: source, account: account, progress: progress) { append in
            for copy in ordered(copies) { try append(copy) }
        }
    }

    /// Writes the copies that `copies` hands over, which must come in id order, holding at most
    /// 1,000 of them encoded. `synchronize` puts the finished file on the disk. `before` runs
    /// ahead of each step on the file, for tests to fail it. Returns the number of copies written.
    @discardableResult
    static func write(
        to url: URL, exportedAt: Date, source: String, account: UUID?, progress: (@Sendable (Int) -> Void)?,
        synchronize: (FileDescriptor) throws -> Void = {
            try FileHandle(fileDescriptor: $0.rawValue, closeOnDealloc: false).synchronize()
        },
        before: @escaping (BackupFileStep) throws -> Void = { _ in },
        copies: ((Copy) throws -> Void) throws -> Void
    ) throws -> Int {
        try before(.create)
        let descriptor = try FileDescriptor.open(
            FilePath(url.path(percentEncoded: false)), .writeOnly, options: [.create, .exclusiveCreate],
            permissions: .ownerReadWrite)
        let file = FileHandle(fileDescriptor: descriptor.rawValue, closeOnDealloc: false)
        var isOpen = true
        do {
            var bytes = opening(exportedAt: exportedAt, source: source, account: account)
            func flush() throws {
                try before(.write)
                try file.write(contentsOf: bytes)
                bytes.removeAll(keepingCapacity: true)
            }
            var count = 0
            try copies { copy in
                append(copy, isFirst: count == 0, to: &bytes)
                count += 1
                if count.isMultiple(of: copiesPerWrite) { try flush() }
                if count.isMultiple(of: copiesPerReport) { progress?(count) }
            }
            appendClosing(hasCopies: count > 0, to: &bytes)
            try flush()
            try before(.synchronize)
            try synchronize(descriptor)
            try before(.close)
            // A failed close still gives the descriptor up. `FileHandle.close()` hides the error.
            isOpen = false
            try descriptor.close()
            return count
        } catch {
            if isOpen { try? descriptor.close() }
            try? FileManager.default.removeItem(at: url)
            throw error
        }
    }

    private static func ordered(_ copies: [Copy]) -> [Copy] {
        copies.sorted { CopyID.precedes($0.id, $1.id) }
    }

    // Layout

    private static func opening(exportedAt: Date, source: String, account: UUID?) -> [UInt8] {
        var bytes = Array(#"{"format":"\#(BackupFormat.formatName)","version":\#(BackupFormat.version)"#.utf8)
        append(#","exported_at":"#, Timestamp.string(from: exportedAt), to: &bytes)
        append(#","source":"#, source, to: &bytes)
        append(#","account":"#, account.map(CopyID.text), to: &bytes)
        bytes.append(contentsOf: #","copies":["#.utf8)
        bytes.append(lineFeed)
        return bytes
    }

    private static func append(_ copy: Copy, isFirst: Bool, to bytes: inout [UInt8]) {
        if !isFirst {
            bytes.append(UInt8(ascii: ","))
            bytes.append(lineFeed)
        }
        append(#"{"id":"#, CopyID.text(copy.id), to: &bytes)
        append(#","game":"#, copy.game, to: &bytes)
        append(#","name":"#, copy.name, to: &bytes)
        append(#","set_code":"#, copy.setCode, to: &bytes)
        append(#","collector_number":"#, copy.collectorNumber, to: &bytes)
        append(#","catalog_print_id":"#, copy.catalogPrintID.map(CopyID.text), to: &bytes)
        append(#","finish":"#, copy.finish.rawValue, to: &bytes)
        append(#","condition":"#, copy.condition.rawValue, to: &bytes)
        append(#","notes":"#, copy.notes, to: &bytes)
        append(#","inserted_at":"#, Timestamp.string(from: copy.insertedAt), to: &bytes)
        append(#","updated_at":"#, Timestamp.string(from: copy.updatedAt), to: &bytes)
        bytes.append(UInt8(ascii: "}"))
    }

    private static func appendClosing(hasCopies: Bool, to bytes: inout [UInt8]) {
        if hasCopies { bytes.append(lineFeed) }
        bytes.append(contentsOf: "]}".utf8)
        bytes.append(lineFeed)
    }

    private static let lineFeed = UInt8(ascii: "\n")

    /// A member's punctuation and name, then its value, or null.
    private static func append(_ label: StaticString, _ value: String?, to bytes: inout [UInt8]) {
        label.withUTF8Buffer { bytes.append(contentsOf: $0) }
        if let value {
            JSONEscaping.append(value, to: &bytes)
        } else {
            bytes.append(contentsOf: "null".utf8)
        }
    }
}
