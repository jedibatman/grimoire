// A disk that fills while SQLite commits: SQLite writes the whole transaction to the -wal file,
// and then cannot grow the -shm index. From then on no file can grow, as on a full disk, though
// what a file already holds can be written over. It replaces the process's file layer, so it is
// only for a process of its own.
#if os(macOS)
import Foundation
import GRDB
import SQLite3

/// Ends the process as a kill does: nothing more runs in it.
func dieAsIfKilled() -> Never {
    kill(getpid(), SIGKILL)
    while true { sleep(1) }
}

enum FillingDisk {
    private struct State {
        var isFilling = false, isFull = false, refusedWrites = 0
        var whenFull: @Sendable () -> Void = {}
    }

    private static let lock = NSLock()
    nonisolated(unsafe) private static var state = State()
    nonisolated(unsafe) private static var system: UnsafeMutablePointer<sqlite3_vfs>!
    /// The system's own functions, the same for every file.
    nonisolated(unsafe) private static var methods: sqlite3_io_methods!

    /// Every database opened from here on sees the disk that `fill` fills.
    static func install() {
        system = sqlite3_vfs_find(nil)
        let disk = UnsafeMutablePointer<sqlite3_vfs>.allocate(capacity: 1)
        disk.initialize(to: system.pointee)
        disk.pointee.zName = UnsafePointer(strdup("filling-disk"))
        disk.pointee.pNext = nil
        disk.pointee.xOpen = { _, name, file, flags, outFlags in
            let result = FillingDisk.system.pointee.xOpen(FillingDisk.system, name, file, flags, outFlags)
            if result == SQLITE_OK, let file { FillingDisk.replaceMethods(of: file) }
            return result
        }
        precondition(sqlite3_vfs_register(disk, 1) == SQLITE_OK)
    }

    /// The disk is full once SQLite next grows the -shm index; `whenFull` runs then.
    static func fill(whenFull: @escaping @Sendable () -> Void = {}) {
        lock.withLock { (state.isFilling, state.whenFull) = (true, whenFull) }
    }

    /// The writes refused because the disk was full.
    static var refusedWrites: Int { lock.withLock { state.refusedWrites } }

    private static func refusesToGrowIndex() -> Bool {
        let whenFull = lock.withLock { () -> (@Sendable () -> Void)? in
            guard state.isFilling else { return nil }
            defer { state.isFull = true }
            return state.isFull ? {} : state.whenFull
        }
        whenFull?()
        return whenFull != nil
    }

    private static func refusesWrite(to end: Int64, of file: UnsafeMutablePointer<sqlite3_file>?) -> Bool {
        var size: Int64 = 0
        return lock.withLock {
            guard state.isFull, methods.xFileSize(file, &size) != SQLITE_OK || end > size else { return false }
            state.refusedWrites += 1
            return true
        }
    }

    private static func replaceMethods(of file: UnsafeMutablePointer<sqlite3_file>) {
        guard let original = file.pointee.pMethods, original.pointee.iVersion >= 2, original.pointee.xShmMap != nil else { return }
        let copy = UnsafeMutablePointer<sqlite3_io_methods>.allocate(capacity: 1)
        copy.initialize(to: original.pointee)
        copy.pointee.xShmMap = { file, region, size, extends, address in
            if extends != 0, region > 0, FillingDisk.refusesToGrowIndex() { return ResultCode.SQLITE_IOERR_SHMSIZE.rawValue }
            return FillingDisk.methods.xShmMap(file, region, size, extends, address)
        }
        copy.pointee.xWrite = { file, bytes, count, offset in
            if FillingDisk.refusesWrite(to: offset + Int64(count), of: file) { return SQLITE_FULL }
            return FillingDisk.methods.xWrite(file, bytes, count, offset)
        }
        lock.withLock { methods = original.pointee }
        file.pointee.pMethods = UnsafePointer(copy)
    }
}
#endif
