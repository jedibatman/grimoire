// The Search tab, driven as the reader drives it (change add-ios-catalog-and-collection, task
// 10.5, Decisions 5, 16, and 19). Each test launches with GRIMOIRE_UI_TESTING=1: an empty user
// database in memory, the real bundled catalog, and no network.
import XCTest

final class SearchTests: XCTestCase {
    private let timeout: TimeInterval = 30

    override func setUp() {
        continueAfterFailure = false
    }

    @MainActor
    private func launchOnSearch() -> XCUIApplication {
        let app = XCUIApplication()
        app.launchEnvironment["GRIMOIRE_UI_TESTING"] = "1"
        app.launch()
        XCTAssertTrue(app.wait(for: .runningForeground, timeout: timeout))
        let search = app.tabBars.buttons["Search"]
        XCTAssertTrue(search.waitForExistence(timeout: timeout))
        search.tap()
        return app
    }

    @MainActor
    private func search(_ app: XCUIApplication, _ text: String) {
        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: timeout))
        field.tap()
        field.typeText(text)
    }

    @MainActor
    private func element(_ query: XCUIElementQuery, _ format: String, _ arguments: String...) -> XCUIElement {
        query.matching(NSPredicate(format: format, argumentArray: arguments)).firstMatch
    }

    /// Taps the enlarged image viewer's shade, halfway between the bottom of `image`, its
    /// image's frame, and the bottom of the screen.
    @MainActor
    private func tapBackdrop(_ app: XCUIApplication, below image: CGRect) {
        let bottom = app.frame.maxY
        XCTAssertGreaterThan(bottom - image.maxY, 88, "Too little shade below \(image)")
        app.coordinate(withNormalizedOffset: .zero)
            .withOffset(CGVector(dx: image.midX, dy: (image.maxY + bottom) / 2))
            .tap()
    }

    @MainActor
    func testSearchOpenAddOneAndUndo() throws {
        let app = launchOnSearch()
        search(app, "lightning bolt")

        let row = element(app.buttons, "label BEGINSWITH %@", "Lightning Bolt,")
        XCTAssertTrue(row.waitForExistence(timeout: timeout))
        let notOwned = XCTNSPredicateExpectation(
            predicate: NSPredicate(format: "label CONTAINS %@", "Not Owned"), object: row)
        XCTAssertEqual(XCTWaiter().wait(for: [notOwned], timeout: timeout), .completed, "Row: \(row.label)")
        XCTAssertNotNil(row.label.range(of: #"\d[\d,]* Prints"#, options: .regularExpression), "Row: \(row.label)")

        row.tap()
        XCTAssertTrue(app.staticTexts["Prints"].waitForExistence(timeout: timeout))
        XCTAssertTrue(element(app.staticTexts, "label BEGINSWITH %@", "Prices as of ").waitForExistence(timeout: timeout))
        let addOne = element(app.buttons, "label MATCHES %@", "^Add [^ ]+ #[^ ]+$")
        XCTAssertTrue(addOne.waitForExistence(timeout: timeout))
        // The print row this Add belongs to, found by its `{SET} #{number}`.
        let title = String(addOne.label.dropFirst("Add ".count))
        let printRow = app.descendants(matching: .any).matching(identifier: "print \(title)").firstMatch
        XCTAssertTrue(printRow.waitForExistence(timeout: timeout), "No row for \(title)")
        let show = printRow.buttons["show \(title)"]
        XCTAssertTrue(show.exists, "No show button for \(title)")
        XCTAssertTrue(show.label.contains(title), show.label)
        XCTAssertTrue(printRow.staticTexts["Not Owned"].waitForExistence(timeout: timeout))
        XCTAssertFalse(app.staticTexts["Owned: 1"].exists)
        addOne.tap()
        let added = element(
            app.staticTexts, "label BEGINSWITH %@ AND label ENDSWITH %@", "Added 1 Lightning Bolt (", "You now own 1.")
        XCTAssertTrue(added.waitForExistence(timeout: timeout))
        XCTAssertTrue(printRow.staticTexts["Owned: 1"].waitForExistence(timeout: timeout))

        app.buttons["Undo"].tap()
        let removed = element(app.staticTexts, "label BEGINSWITH %@", "Removed the copy of Lightning Bolt (")
        XCTAssertTrue(removed.waitForExistence(timeout: timeout))
        XCTAssertTrue(printRow.staticTexts["Not Owned"].waitForExistence(timeout: timeout))
        XCTAssertFalse(printRow.staticTexts["Owned: 1"].exists)
    }

    /// Opening the enlarged image and closing it keeps Add's Undo toast: the screen did not
    /// go away.
    @MainActor
    func testTheImageViewerKeepsTheUndoToast() throws {
        let app = launchOnSearch()
        search(app, "lightning bolt")
        let row = element(app.buttons, "label BEGINSWITH %@", "Lightning Bolt,")
        XCTAssertTrue(row.waitForExistence(timeout: timeout))
        row.tap()
        let addOne = element(app.buttons, "label MATCHES %@", "^Add [^ ]+ #[^ ]+$")
        XCTAssertTrue(addOne.waitForExistence(timeout: timeout))
        addOne.tap()
        XCTAssertTrue(app.buttons["Undo"].waitForExistence(timeout: timeout))

        let image = app.descendants(matching: .any).matching(identifier: "card image").firstMatch
        for _ in 0..<5 where !(image.exists && image.isHittable) {
            app.swipeDown()
        }
        image.tap()
        let close = app.buttons["Close Enlarged Image"]
        XCTAssertTrue(close.waitForExistence(timeout: timeout))
        let enlarged = app.descendants(matching: .any).matching(identifier: "enlarged image").firstMatch
        XCTAssertTrue(enlarged.waitForExistence(timeout: timeout))
        tapBackdrop(app, below: enlarged.frame)
        XCTAssertTrue(close.waitForNonExistence(timeout: timeout))
        XCTAssertTrue(app.buttons["Undo"].waitForExistence(timeout: 2), "The Undo toast went away")
    }

    @MainActor
    func testANonsenseQueryShowsNoCardsFound() {
        let app = launchOnSearch()
        search(app, "qzxvqzxv")
        XCTAssertTrue(app.staticTexts["No Cards Found"].waitForExistence(timeout: timeout))
    }
}
