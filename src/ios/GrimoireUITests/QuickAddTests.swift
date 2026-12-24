// Quick Add, whose screen is titled Add Cards, driven as the reader drives it (change
// add-ios-catalog-and-collection, task 11.4, Decision 16, and the spec's "Phone Quick Add"; the
// labels are change shorten-ios-add-labels, Decision 1; the list's place after Undo is change
// keep-add-cards-list-in-place). Each test launches with
// GRIMOIRE_UI_TESTING=1: an empty user database in memory, the real bundled catalog, and no
// network. While Add Cards is open, `app.buttons["Add"]` would also find the Collection bar's
// button behind the sheet, so no test asks for it.
import XCTest

final class QuickAddTests: XCTestCase {
    private let timeout: TimeInterval = 30

    override func setUp() {
        continueAfterFailure = false
    }

    @MainActor
    private func element(_ query: XCUIElementQuery, _ format: String, _ arguments: Any...) -> XCUIElement {
        query.matching(NSPredicate(format: format, argumentArray: arguments)).firstMatch
    }

    /// The first option's card name, once options whose names contain `text` show. An option
    /// reads `{name} · {SET} #{number}, …`; a Collection row behind the sheet reads
    /// `{name}, {SET} #{number} · …`, so the pattern leaves those out.
    @MainActor
    private func firstOptionName(_ app: XCUIApplication, containing text: String) -> String {
        let option = element(
            app.buttons, "label MATCHES %@ AND label CONTAINS[c] %@", "^[^,·]+ · [^,·]+ #[^,·]+(, .*)?$", text)
        XCTAssertTrue(option.waitForExistence(timeout: timeout), "No option for \(text)")
        return String(option.label.prefix { $0 != "·" }).trimmingCharacters(in: .whitespaces)
    }

    /// Waits until the option for `name` says the reader owns one copy: its add was saved.
    @MainActor
    private func waitForOwnedOne(_ app: XCUIApplication, _ name: String) {
        let owned = element(app.buttons, "label BEGINSWITH %@ AND label CONTAINS %@", "\(name) · ", "Owned: 1")
        XCTAssertTrue(owned.waitForExistence(timeout: timeout), "\(name) was not added")
    }

    /// Scrolls the Add Cards list up. The drag stays between the title bar and the keyboard, when
    /// one shows: `swipeUp()` starts at a set share of the screen's height, which on a small phone
    /// is on the keyboard, and then the list does not move.
    @MainActor
    private func scrollList(_ app: XCUIApplication) {
        let top = app.navigationBars["Add Cards"].frame.maxY
        let keyboard = app.keyboards.firstMatch.exists ? app.keyboards.firstMatch.frame : .zero
        // The suggestions above the keys are not in the keyboard's frame, so the drag starts well above it.
        let height = (keyboard.isEmpty ? app.frame.maxY : keyboard.minY) - top
        let origin = app.coordinate(withNormalizedOffset: .zero)
        func point(_ share: CGFloat) -> XCUICoordinate {
            origin.withOffset(CGVector(dx: app.frame.width / 2, dy: top + height * share))
        }
        point(0.75).press(forDuration: 0.05, thenDragTo: point(0.1))
    }

    /// The top of `row` once it has not moved for a second, so a scroll under way has ended.
    @MainActor
    private func settledMinY(_ row: XCUIElement) -> CGFloat {
        var top = row.frame.minY
        for _ in 0..<10 {
            Thread.sleep(forTimeInterval: 1)
            let now = row.frame.minY
            if now == top { return top }
            top = now
        }
        XCTFail("The list did not stop scrolling")
        return top
    }

    /// Launches on Collection, opens Add Cards with the bar's Add, and answers the Card Name
    /// field, which has keyboard focus.
    @MainActor
    private func openAddCards(_ app: XCUIApplication) -> XCUIElement {
        app.launchEnvironment["GRIMOIRE_UI_TESTING"] = "1"
        app.launch()
        XCTAssertTrue(app.wait(for: .runningForeground, timeout: timeout))
        let add = element(app.navigationBars["Collection"].buttons, "label == %@", "Add")
        XCTAssertTrue(add.waitForExistence(timeout: timeout), "No Add in the Collection bar")
        add.tap()

        XCTAssertTrue(app.navigationBars["Add Cards"].waitForExistence(timeout: timeout), "No Add Cards screen")
        let field = app.textFields["Card Name"]
        XCTAssertTrue(field.waitForExistence(timeout: timeout))
        let focused = XCTNSPredicateExpectation(predicate: NSPredicate(format: "hasKeyboardFocus == YES"), object: field)
        XCTAssertEqual(XCTWaiter().wait(for: [focused], timeout: timeout), .completed, "Card Name has no focus")
        return field
    }

    @MainActor
    func testAddTwoCardsWithReturnAndUndoTheNewest() {
        let app = XCUIApplication()
        let field = openAddCards(app)
        field.typeText("counter")
        let counter = firstOptionName(app, containing: "counter")
        field.typeText("\n")
        waitForOwnedOne(app, counter)

        // The field kept its focus and selected its text, so typing replaces it.
        field.typeText("bolt")
        let bolt = firstOptionName(app, containing: "bolt")
        field.typeText("\n")
        waitForOwnedOne(app, bolt)
        XCTAssertEqual(field.value as? String, "bolt")

        // Added This Visit lists both, newest first, below the options.
        let boltRow = element(app.staticTexts, "label BEGINSWITH %@ AND label ENDSWITH %@", "\(bolt) · ", " · Near Mint")
        let counterRow = element(app.staticTexts, "label BEGINSWITH %@ AND label ENDSWITH %@", "\(counter) · ", " · Near Mint")
        for _ in 0..<6 where !(counterRow.exists && counterRow.isHittable) {
            scrollList(app)
        }
        XCTAssertTrue(counterRow.waitForExistence(timeout: timeout), "No log row for \(counter)")
        XCTAssertTrue(boltRow.exists, "No log row for \(bolt)")
        XCTAssertLessThan(boltRow.frame.minY, counterRow.frame.minY, "The newest add is not first")
        XCTAssertTrue(element(app.staticTexts, "label CONTAINS[c] %@", "Added This Visit").exists)

        let undo = element(app.buttons, "label BEGINSWITH %@", "Undo \(bolt) ")
        XCTAssertTrue(undo.exists)
        // Undo keeps the list's place, whether or not a keyboard shows (change
        // keep-add-cards-list-in-place, Decision 3). The undone row loses its button and gets a
        // little shorter, so the row below may move by less than a row.
        let place = settledMinY(counterRow)
        undo.tap()
        let removed = app.staticTexts["Removed"]
        XCTAssertTrue(removed.waitForExistence(timeout: timeout))
        XCTAssertEqual(settledMinY(counterRow), place, accuracy: 44, "Undo moved the list")
        XCTAssertTrue(removed.isHittable, "The undone row is out of view")
        XCTAssertEqual(field.value(forKey: "hasKeyboardFocus") as? Bool, true, "Card Name lost its focus")
        // No add raised a toast.
        XCTAssertFalse(element(app.staticTexts, "label BEGINSWITH %@", "Added 1 ").exists)
    }

    @MainActor
    func testAnOtherPrintsRowAddsThatPrint() {
        let app = XCUIApplication()
        let field = openAddCards(app)
        field.typeText("bolt")
        let bolt = firstOptionName(app, containing: "bolt")
        let otherPrints = app.buttons["Other Prints"]
        XCTAssertTrue(otherPrints.waitForExistence(timeout: timeout))
        otherPrints.tap()

        // Not the option's own print, which Add and Return add too.
        let option = element(app.buttons, "label BEGINSWITH %@", "\(bolt) · ").label
        let own = option.dropFirst("\(bolt) · ".count).prefix { $0 != "," }
        let add = element(app.buttons, "label MATCHES %@ AND label != %@", "^Add [^ ]+ #[^ ]+$", "Add \(own)")
        for _ in 0..<6 where !(add.exists && add.isHittable) {
            scrollList(app)
        }
        XCTAssertTrue(add.waitForExistence(timeout: timeout), "No Other Prints row")
        let title = String(add.label.dropFirst("Add ".count))
        add.tap()

        let undo = element(app.buttons, "label BEGINSWITH %@ AND label ENDSWITH %@", "Undo \(bolt)", " \(title)")
        for _ in 0..<10 where !undo.exists {
            scrollList(app)
        }
        XCTAssertTrue(undo.waitForExistence(timeout: timeout), "No Added This Visit row for \(bolt) \(title)")
    }
}
