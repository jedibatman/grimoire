// The Collection toolbar's Filters and Add (change shorten-ios-add-labels, Decisions 4 to 6, and
// the spec's "Collection And Search Tabs"): two buttons, each in its own glass, not one capsule.
// A UI test cannot see the glass, so it measures the gap between the buttons, which is wider
// when a spacer splits them. The test launches with GRIMOIRE_UI_TESTING=1: an empty user database
// in memory, the real bundled catalog, and no network.
import XCTest

final class CollectionToolbarTests: XCTestCase {
    private let timeout: TimeInterval = 30
    /// Between the two gaps measured on iOS 27.2: 16 points when the buttons share one capsule,
    /// and 20 points when a spacer splits them.
    private let minimumGap: CGFloat = 18

    override func setUp() {
        continueAfterFailure = false
    }

    @MainActor
    private func barButton(_ app: XCUIApplication, _ label: String) -> XCUIElement {
        app.navigationBars["Collection"].buttons.matching(NSPredicate(format: "label == %@", label)).firstMatch
    }

    /// The buttons' frames once both are hittable and each reads the same twice, 0.3 seconds
    /// apart, so the bar has settled; the last reading after 10 seconds.
    @MainActor
    private func settledFrames(_ first: XCUIElement, _ second: XCUIElement) -> (CGRect, CGRect) {
        let deadline = Date(timeIntervalSinceNow: 10)
        var last = (first.frame, second.frame)
        while Date() < deadline {
            RunLoop.current.run(until: Date(timeIntervalSinceNow: 0.3))
            let now = (first.frame, second.frame)
            if now == last, first.isHittable, second.isHittable { return now }
            last = now
        }
        return last
    }

    @MainActor
    func testFiltersAndAddAreSeparateButtons() {
        let app = XCUIApplication()
        app.launchEnvironment["GRIMOIRE_UI_TESTING"] = "1"
        app.launch()
        XCTAssertTrue(app.wait(for: .runningForeground, timeout: timeout))

        // An empty collection, once loaded, has Add alone.
        XCTAssertTrue(app.staticTexts["No Cards Yet"].waitForExistence(timeout: timeout))
        let add = barButton(app, "Add")
        let filters = barButton(app, "Filters")
        XCTAssertTrue(add.waitForExistence(timeout: timeout), "No Add in the Collection bar")
        XCTAssertFalse(filters.exists)
        XCTAssertFalse(barButton(app, "Quick Add").exists)

        add.tap()
        let field = app.textFields["Card Name"]
        XCTAssertTrue(field.waitForExistence(timeout: timeout))
        let focused = XCTNSPredicateExpectation(predicate: NSPredicate(format: "hasKeyboardFocus == YES"), object: field)
        XCTAssertEqual(XCTWaiter().wait(for: [focused], timeout: timeout), .completed, "Card Name has no focus")
        field.typeText("bolt\n")
        let owned = app.buttons.matching(NSPredicate(format: "label CONTAINS %@", "Owned: 1")).firstMatch
        XCTAssertTrue(owned.waitForExistence(timeout: timeout), "Nothing was added")
        app.navigationBars["Add Cards"].buttons["Done"].tap()

        XCTAssertTrue(filters.waitForExistence(timeout: timeout), "No Filters in the Collection bar")
        let (filtersFrame, addFrame) = settledFrames(filters, add)
        let gap = addFrame.minX - filtersFrame.maxX
        let measured = XCTAttachment(string: "Filters \(filtersFrame), Add \(addFrame), gap \(gap)")
        measured.name = "Toolbar gap"
        measured.lifetime = .keepAlways
        self.add(measured)
        XCTAssertTrue(filters.isHittable)
        XCTAssertTrue(add.isHittable)
        XCTAssertFalse(filtersFrame.intersects(addFrame), "\(filtersFrame) meets \(addFrame)")
        XCTAssertGreaterThan(addFrame.minX, filtersFrame.maxX)
        XCTAssertGreaterThanOrEqual(gap, minimumGap, "Filters and Add share one capsule")
    }
}
