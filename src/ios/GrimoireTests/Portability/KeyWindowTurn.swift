// The scene has one key window, and iOS takes the keyboard, and the scroll that follows it, away
// from any other. Tests that need it, or that show windows which take it, run one after another.
import Testing

/// Holds the key window for a test, or for a whole suite.
struct KeyWindowTurn: SuiteTrait, TestTrait, TestScoping {
    private actor Turn {
        static let shared = Turn()
        private var isTaken = false
        private var waiting: [CheckedContinuation<Void, Never>] = []

        func take() async {
            guard isTaken else { return isTaken = true }
            await withCheckedContinuation { waiting.append($0) }
        }

        func pass() {
            if waiting.isEmpty { isTaken = false } else { waiting.removeFirst().resume() }
        }
    }

    func provideScope(for test: Test, testCase: Test.Case?, performing work: @Sendable () async throws -> Void) async throws {
        await Turn.shared.take()
        do { try await work() } catch {
            await Turn.shared.pass()
            throw error
        }
        await Turn.shared.pass()
    }
}

extension Trait where Self == KeyWindowTurn {
    static var keyWindow: Self { Self() }
}
