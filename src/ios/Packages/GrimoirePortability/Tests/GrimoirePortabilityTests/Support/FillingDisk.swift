// A disk that fills while SQLite commits: SQLite writes the whole transaction to the -wal file,
// and then cannot grow the -shm index. It replaces the process's file layer, so it is only for a
// process of its own.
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
    private static let lock = NSLock()
    nonisolated(unsafe) private static var isFull = false
    nonisolated(unsafe) private static var system: UnsafeMutablePointer<sqlite3_vfs>!
    nonisolated(unsafe) private static var systemShmMap: (@convention(c) (
        UnsafeMutablePointer<sqlite3_file>?, CInt, CInt, CInt, UnsafeMutablePointer<UnsafeMutableRawPointer?>?
    ) -> CInt)!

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

    static func fill() { lock.withLock { isFull = true } }

    private static func replaceMethods(of file: UnsafeMutablePointer<sqlite3_file>) {
        guard let methods = file.pointee.pMethods, methods.pointee.iVersion >= 2, let shmMap = methods.pointee.xShmMap else { return }
        let copy = UnsafeMutablePointer<sqlite3_io_methods>.allocate(capacity: 1)
        copy.initialize(to: methods.pointee)
        copy.pointee.xShmMap = { file, region, size, extends, address in
            let isRefused = FillingDisk.lock.withLock { FillingDisk.isFull } && extends != 0 && region > 0
            return isRefused ? ResultCode.SQLITE_IOERR_SHMSIZE.rawValue : FillingDisk.systemShmMap(file, region, size, extends, address)
        }
        lock.withLock { systemShmMap = shmMap }
        file.pointee.pMethods = UnsafePointer(copy)
    }
}
#endif
