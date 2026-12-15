// The device's network status (change add-ios-catalog-and-collection, Decisions 8 and 19):
// one NWPathMonitor, started in init on a private serial queue and never reassigned. The
// latest path flags and the change streams' continuations live in a Mutex, so every read and
// write is serialized; that is what makes `@unchecked Sendable` sound.
import Foundation
import Network
import Synchronization

public final class SystemNetworkStatus: NetworkStatus, @unchecked Sendable {
    private struct State {
        var available: Bool
        var constrained: Bool
        var listeners: [UUID: AsyncStream<Void>.Continuation] = [:]
    }

    private let monitor = NWPathMonitor()
    private let queue = DispatchQueue(label: "Grimoire.SystemNetworkStatus")
    private let state: Mutex<State>

    public init() {
        let path = monitor.currentPath
        state = Mutex(State(available: path.status == .satisfied, constrained: path.isConstrained))
        monitor.pathUpdateHandler = { [weak self] path in self?.record(path) }
        monitor.start(queue: queue)
    }

    deinit {
        monitor.cancel()
        let listeners = state.withLock { Array($0.listeners.values) }
        listeners.forEach { $0.finish() }
    }

    public var isAvailable: Bool { state.withLock { $0.available } }
    public var isConstrained: Bool { state.withLock { $0.constrained } }

    /// Yields each time either flag changes.
    public func changes() -> AsyncStream<Void> {
        let (stream, continuation) = AsyncStream<Void>.makeStream(bufferingPolicy: .bufferingNewest(1))
        let id = UUID()
        continuation.onTermination = { [weak self] _ in
            self?.state.withLock { _ = $0.listeners.removeValue(forKey: id) }
        }
        state.withLock { $0.listeners[id] = continuation }
        return stream
    }

    private func record(_ path: NWPath) {
        let listeners = state.withLock { state -> [AsyncStream<Void>.Continuation] in
            let available = path.status == .satisfied
            let constrained = path.isConstrained
            guard available != state.available || constrained != state.constrained else { return [] }
            state.available = available
            state.constrained = constrained
            return Array(state.listeners.values)
        }
        listeners.forEach { $0.yield() }
    }
}
