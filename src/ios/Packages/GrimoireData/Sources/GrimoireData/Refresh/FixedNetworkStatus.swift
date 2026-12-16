// A network status that never changes (change add-ios-catalog-and-collection, Decision 19):
// the UI test switch passes `FixedNetworkStatus(available: false)`, so the refresher never
// starts a run, and package tests use it for a network they do not need to move.
public struct FixedNetworkStatus: NetworkStatus {
    private let available: Bool
    private let constrained: Bool

    public init(available: Bool, constrained: Bool = false) {
        self.available = available
        self.constrained = constrained
    }

    public var isAvailable: Bool { available }
    public var isConstrained: Bool { constrained }

    /// A stream that ends at once without yielding: these flags never change.
    public func changes() -> AsyncStream<Void> { AsyncStream { $0.finish() } }
}
