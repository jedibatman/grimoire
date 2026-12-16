// Quick Add, driven as the reader drives it (change add-ios-catalog-and-collection, task 11.4,
// Decision 16, and the spec's "Phone Quick Add"). Each test launches with GRIMOIRE_UI_TESTING=1:
// an empty user database in memory, the real bundled catalog, and no network.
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

    @MainActor
    func testAddTwoCardsWithReturnAndUndoTheNewest() {
        let app = XCUIApplication()
        app.launchEnvironment["GRIMOIRE_UI_TESTING"] = "1"
        app.launch()
        XCTAssertTrue(app.wait(for: .runningForeground, timeout: timeout))
        let quickAdd = app.navigationBars.buttons["Quick Add"]
        XCTAssertTrue(quickAdd.waitForExistence(timeout: timeout))
        quickAdd.tap()

        let field = app.textFields["Card Name"]
        XCTAssertTrue(field.waitForExistence(timeout: timeout))
        field.tap()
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
            app.swipeUp()
        }
        XCTAssertTrue(counterRow.waitForExistence(timeout: timeout), "No log row for \(counter)")
        XCTAssertTrue(boltRow.exists, "No log row for \(bolt)")
        XCTAssertLessThan(boltRow.frame.minY, counterRow.frame.minY, "The newest add is not first")
        XCTAssertTrue(element(app.staticTexts, "label CONTAINS[c] %@", "Added This Visit").exists)

        let undo = element(app.buttons, "label BEGINSWITH %@", "Undo \(bolt) ")
        XCTAssertTrue(undo.exists)
        undo.tap()
        XCTAssertTrue(app.staticTexts["Removed"].waitForExistence(timeout: timeout))
        // No add raised a toast.
        XCTAssertFalse(element(app.staticTexts, "label BEGINSWITH %@", "Added 1 ").exists)
    }
}
