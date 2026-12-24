// The Add Cards list keeps its place when iOS announces its keyboard again (change
// keep-add-cards-list-in-place, Decisions 1 and 2). With a hardware keyboard, the first tap
// after typing posts "keyboard did show", and a focused UITextField answers by scrolling its
// list back to itself; Undo then lost the reader's place. Each test hosts a list in a short
// window, scrolls its field partly out of view, and posts that notification itself, so the
// defect shows on any simulator. The control shows that iOS still scrolls a plain form.
import Combine
import GrimoireData
import SwiftUI
import Testing
import UIKit

@testable import Grimoire

/// Serialized, because each test needs the key window.
@MainActor
@Suite(.serialized, .keyWindow)
struct AddCardsScrollTests {
    /// How far each test scrolls the list down: enough to cover part of the field.
    static let scrollDistance: CGFloat = 90

    /// What a test does between the field's first focus and the scroll.
    enum Focus: CaseIterable {
        case once
        /// The field becomes first responder again while focused, as after an Other Prints Add.
        /// UIKit then observes the notification again, with no "did begin editing".
        case again
    }

    /// A focused text field in the first row of a form long enough to scroll.
    private struct PlainForm: View {
        @State private var text = ""
        @FocusState private var focused: Bool

        var body: some View {
            NavigationStack {
                Form {
                    TextField("Plain", text: $text).focused($focused)
                    ForEach(0..<20, id: \.self) { Text("Row \($0)") }
                }
                .navigationTitle("Plain")
                .navigationBarTitleDisplayMode(.inline)
                .onAppear { focused = true }
            }
        }
    }

    /// Keeps the on-screen keyboard down for each field that begins editing, as a hardware keyboard
    /// does, until the answer is released. In a full run that keyboard comes up seconds late, and
    /// then moves the list, or lays it out again, in the middle of a test's own scroll.
    private static func keepingKeyboardDown() -> AnyCancellable {
        NotificationCenter.default.publisher(for: UITextField.textDidBeginEditingNotification).sink { note in
            MainActor.assumeIsolated {
                guard let field = note.object as? UITextField, field.inputView == nil else { return }
                field.inputView = UIView()
                field.reloadInputViews()
            }
        }
    }

    private static func first<Found: UIView>(_ type: Found.Type, in view: UIView) -> Found? {
        if let found = view as? Found { return found }
        for subview in view.subviews {
            if let found = first(type, in: subview) { return found }
        }
        return nil
    }

    /// Hosts `root` in a short window and answers how far the list moved when the notification
    /// was posted with the field partly out of view.
    private func movement(of root: some View, focus: Focus) async throws -> CGFloat {
        let scene = try #require(UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }.first)
        let window = UIWindow(windowScene: scene)
        window.frame = CGRect(x: 0, y: 0, width: 402, height: 300)
        let host = UIHostingController(rootView: root)
        window.rootViewController = host
        let keyboardDown = Self.keepingKeyboardDown()
        defer { keyboardDown.cancel() }
        window.makeKeyAndVisible()
        defer { window.isHidden = true }

        let (list, field) = try await focusedField(in: window, host.view)
        _ = try await settledOffset(of: list)
        if focus == .again {
            #expect(field.becomeFirstResponder())
        }
        let top = try await settledOffset(of: list)
        list.setContentOffset(CGPoint(x: 0, y: top + Self.scrollDistance), animated: true)
        let scrolled = try await settledOffset(of: list)
        try #require(abs(scrolled - top - Self.scrollDistance) < 1, "The list did not scroll: \(top) to \(scrolled)")

        window.makeKey()
        try #require(window.isKeyWindow && field.isFirstResponder, "The field cannot scroll the list")
        NotificationCenter.default.post(name: UIResponder.keyboardDidShowNotification, object: nil)
        try await Task.sleep(for: .milliseconds(800))
        try #require(field.isFirstResponder, "The field lost focus, so it could not have scrolled the list")
        return list.contentOffset.y - scrolled
    }

    /// The list and its text field, once the field is first responder and the list has rows,
    /// waiting at most 10 seconds. Another suite may take the key window meanwhile, so each
    /// check takes it back.
    private func focusedField(in window: UIWindow, _ view: UIView) async throws -> (UICollectionView, UITextField) {
        let deadline = ContinuousClock.now + .seconds(10)
        while ContinuousClock.now < deadline {
            if let list = Self.first(UICollectionView.self, in: view), list.contentSize.height > 0,
               let field = Self.first(UITextField.self, in: list), field.isFirstResponder {
                return (list, field)
            }
            if !window.isKeyWindow { window.makeKey() }
            try await Task.sleep(for: .milliseconds(100))
        }
        throw Timeout(description: "The text field did not take focus in 10 seconds")
    }

    /// The list's offset once it has not changed for half a second, waiting at most 10 seconds.
    private func settledOffset(of list: UIScrollView) async throws -> CGFloat {
        let deadline = ContinuousClock.now + .seconds(10)
        var offset = list.contentOffset.y
        var since = ContinuousClock.now
        while ContinuousClock.now < deadline {
            try await Task.sleep(for: .milliseconds(50))
            if list.contentOffset.y != offset {
                offset = list.contentOffset.y
                since = .now
            } else if ContinuousClock.now - since >= .milliseconds(500) {
                return offset
            }
        }
        throw Timeout(description: "The list did not stop scrolling in 10 seconds")
    }

    private struct Timeout: Error, CustomStringConvertible {
        let description: String
    }

    @Test(arguments: Focus.allCases)
    func theAddCardsListStaysPut(focus: Focus) async throws {
        let folder = try ScratchFolder()
        let appModel = AppModel(
            userDatabase: { try .inMemory() }, eventLog: { try Fixture.eventLog() },
            refreshTransport: OfflineScryfallTransport(), networkStatus: FixedNetworkStatus(available: false),
            imageDirectory: folder.url)
        await appModel.launch()

        let moved = try await movement(of: QuickAddSheet(appModel: appModel).environment(appModel), focus: focus)
        #expect(abs(moved) < 1, "The list moved \(moved) points")
    }

    /// If this fails, iOS no longer scrolls a list for this notification: QuickAddSheet's
    /// removal and this file can go.
    @Test func aPlainFormJumpsToItsField() async throws {
        let moved = try await movement(of: PlainForm(), focus: .once)
        #expect(moved < -10, "The list moved \(moved) points")
    }
}
