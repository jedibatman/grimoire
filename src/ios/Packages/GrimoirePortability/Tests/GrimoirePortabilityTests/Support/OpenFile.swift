import Foundation

/// The descriptor this process has open on a file, for tests that act on a writer's own.
struct OpenFile: Sendable {
    let descriptor: Int32
    private let device: dev_t
    private let inode: ino_t

    /// Nil when nothing has the file at `url` open.
    init?(_ url: URL) {
        var file = stat()
        guard stat(url.path(percentEncoded: false), &file) == 0 else { return nil }
        for number in 0..<getdtablesize() where Self.is(number, file.st_dev, file.st_ino) {
            (descriptor, device, inode) = (number, file.st_dev, file.st_ino)
            return
        }
        return nil
    }

    /// Whether the descriptor still has that file open, even if the file has been removed.
    var isOpen: Bool { Self.is(descriptor, device, inode) }

    private static func `is`(_ descriptor: Int32, _ device: dev_t, _ inode: ino_t) -> Bool {
        var file = stat()
        return fstat(descriptor, &file) == 0 && file.st_dev == device && file.st_ino == inode
    }
}
