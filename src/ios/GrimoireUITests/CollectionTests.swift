// The Collection tab, driven as the reader drives it (change add-ios-catalog-and-collection,
// task 11.4, Decisions 13, 16, and 19). Each test launches with GRIMOIRE_UI_TESTING=1: an empty
// user database in memory, the real bundled catalog, and no network.
import XCTest

final class CollectionTests: XCTestCase {
    private let timeout: TimeInterval = 30

    override func setUp() {
        continueAfterFailure = false
    }

    @MainActor
    private func launch() -> XCUIApplication {
        let app = XCUIApplication()
        app.launchEnvironment["GRIMOIRE_UI_TESTING"] = "1"
        app.launch()
        XCTAssertTrue(app.wait(for: .runningForeground, timeout: timeout))
        return app
    }

    @MainActor
    private func element(_ query: XCUIElementQuery, _ format: String, _ arguments: String...) -> XCUIElement {
        query.matching(NSPredicate(format: format, argumentArray: arguments)).firstMatch
    }

    @MainActor
    private func elements(_ query: XCUIElementQuery, _ format: String, _ arguments: String...) -> XCUIElementQuery {
        query.matching(NSPredicate(format: format, argumentArray: arguments))
    }

    /// Waits until `query` holds exactly `count` elements.
    @MainActor
    private func waitForCount(_ query: XCUIElementQuery, _ count: Int, _ what: String) {
        let expectation = XCTNSPredicateExpectation(predicate: NSPredicate(format: "count == %d", count), object: query)
        XCTAssertEqual(XCTWaiter().wait(for: [expectation], timeout: timeout), .completed, "Expected \(count) \(what), found \(query.count)")
    }

    /// Adds one Lightning Bolt with a print row's Add on the Search tab, then returns to Collection.
    @MainActor
    private func addLightningBoltFromSearch(_ app: XCUIApplication) {
        app.tabBars.buttons["Search"].tap()
        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: timeout))
        field.tap()
        field.typeText("lightning bolt")
        let row = element(app.buttons, "label BEGINSWITH %@", "Lightning Bolt,")
        XCTAssertTrue(row.waitForExistence(timeout: timeout))
        row.tap()
        let addOne = element(app.buttons, "label MATCHES %@", "^Add [^ ]+ #[^ ]+$")
        XCTAssertTrue(addOne.waitForExistence(timeout: timeout))
        addOne.tap()
        let added = element(app.staticTexts, "label BEGINSWITH %@", "Added 1 Lightning Bolt (")
        XCTAssertTrue(added.waitForExistence(timeout: timeout))
        app.tabBars.buttons["Collection"].tap()
    }

    /// `element` after swiping up until it is on screen: group detail's list builds only the
    /// rows it shows, and the print's image pushes the copies down.
    @MainActor
    private func scrolledTo(_ element: XCUIElement, in app: XCUIApplication) -> XCUIElement {
        for _ in 0..<5 where !(element.exists && element.isHittable) {
            app.swipeUp()
        }
        return element
    }

    /// The Collection rows of Lightning Bolt groups.
    @MainActor
    private func boltRows(_ app: XCUIApplication) -> XCUIElementQuery {
        elements(app.buttons, "label BEGINSWITH %@", "Lightning Bolt,")
    }

    @MainActor
    func testAnEmptyCollectionShowsNoCardsYet() {
        let app = launch()
        XCTAssertTrue(app.staticTexts["No Cards Yet"].waitForExistence(timeout: timeout))
        XCTAssertTrue(app.staticTexts["Add cards from Search, or import a backup or a ManaBox export."].exists)
        XCTAssertTrue(app.buttons["Import Cards"].exists)
        let searchCards = app.buttons["Search Cards"]
        XCTAssertTrue(searchCards.exists)
        searchCards.tap()
        XCTAssertTrue(app.tabBars.buttons["Search"].isSelected)
    }

    @MainActor
    func testAddEditSplitAndCancelADelete() {
        let app = launch()
        XCTAssertTrue(app.staticTexts["No Cards Yet"].waitForExistence(timeout: timeout))
        addLightningBoltFromSearch(app)

        // One row with ×1, read as "1 copy", and the tiles count one copy.
        let row = boltRows(app).firstMatch
        XCTAssertTrue(row.waitForExistence(timeout: timeout))
        waitForCount(boltRows(app), 1, "Lightning Bolt rows")
        XCTAssertTrue(row.label.contains("1 copy"), "Row: \(row.label)")
        XCTAssertTrue(element(app.staticTexts, "label == %@", "Copies, 1").exists
            || element(app.otherElements, "label == %@", "Copies, 1").exists, "No Copies tile of 1")

        // Edit Group to 3 copies.
        row.tap()
        let editGroup = app.buttons["Edit Group"]
        XCTAssertTrue(editGroup.waitForExistence(timeout: timeout))
        // The group's print shows its image (Decision 6).
        XCTAssertTrue(app.descendants(matching: .any)["card image"].firstMatch.exists, "No card image")
        editGroup.tap()
        let increment = app.steppers.firstMatch.buttons["Increment"]
        XCTAssertTrue(increment.waitForExistence(timeout: timeout))
        increment.tap()
        increment.tap()
        app.navigationBars["Edit Group"].buttons["Save"].tap()
        XCTAssertTrue(app.navigationBars["Edit Group"].waitForNonExistence(timeout: timeout))
        XCTAssertTrue(element(app.staticTexts, "label == %@", "Copies, 3").waitForExistence(timeout: timeout))
        app.navigationBars.buttons["Collection"].tap()
        let tripled = boltRows(app).firstMatch
        XCTAssertTrue(element(app.buttons, "label BEGINSWITH %@ AND label CONTAINS %@", "Lightning Bolt,", "3 copies")
            .waitForExistence(timeout: timeout), "Row: \(tripled.label)")

        // Edit Copy on one copy to Light Played: two rows.
        tripled.tap()
        XCTAssertTrue(app.buttons["Edit Group"].waitForExistence(timeout: timeout))
        let copyRow = scrolledTo(element(app.staticTexts, "label BEGINSWITH %@", "Added "), in: app)
        XCTAssertTrue(copyRow.waitForExistence(timeout: timeout))
        copyRow.swipeLeft()
        let editCopy = element(app.buttons, "label BEGINSWITH %@", "Edit Copy")
        XCTAssertTrue(editCopy.waitForExistence(timeout: timeout))
        editCopy.tap()
        let condition = element(app.buttons, "label BEGINSWITH %@", "Condition")
        XCTAssertTrue(condition.waitForExistence(timeout: timeout))
        condition.tap()
        let lightPlayed = app.buttons["Light Played"]
        XCTAssertTrue(lightPlayed.waitForExistence(timeout: timeout))
        lightPlayed.tap()
        app.navigationBars["Edit Copy"].buttons["Save"].tap()
        XCTAssertTrue(app.navigationBars["Edit Copy"].waitForNonExistence(timeout: timeout))
        app.navigationBars.buttons["Collection"].tap()
        waitForCount(boltRows(app), 2, "Lightning Bolt rows")

        // Delete Group asks with the count, and Cancel keeps the group.
        let pair = element(app.buttons, "label BEGINSWITH %@ AND label CONTAINS %@", "Lightning Bolt,", "2 copies")
        XCTAssertTrue(pair.waitForExistence(timeout: timeout))
        pair.tap()
        let delete = app.buttons["Delete Group"]
        XCTAssertTrue(delete.waitForExistence(timeout: timeout))
        delete.tap()
        let alert = app.alerts["Delete 2 Copies Of Lightning Bolt?"]
        XCTAssertTrue(alert.waitForExistence(timeout: timeout))
        alert.buttons["Cancel"].tap()
        XCTAssertTrue(alert.waitForNonExistence(timeout: timeout))
        app.navigationBars.buttons["Collection"].tap()
        waitForCount(boltRows(app), 2, "Lightning Bolt rows")
    }

    @MainActor
    func testConfirmADeleteCopyAndADeleteGroup() {
        let app = launch()
        XCTAssertTrue(app.staticTexts["No Cards Yet"].waitForExistence(timeout: timeout))
        addLightningBoltFromSearch(app)
        let row = boltRows(app).firstMatch
        XCTAssertTrue(row.waitForExistence(timeout: timeout))
        row.tap()

        // Two copies, then Delete Copy on one of them leaves one.
        let editGroup = app.buttons["Edit Group"]
        XCTAssertTrue(editGroup.waitForExistence(timeout: timeout))
        editGroup.tap()
        let increment = app.steppers.firstMatch.buttons["Increment"]
        XCTAssertTrue(increment.waitForExistence(timeout: timeout))
        increment.tap()
        app.navigationBars["Edit Group"].buttons["Save"].tap()
        XCTAssertTrue(element(app.staticTexts, "label == %@", "Copies, 2").waitForExistence(timeout: timeout))
        let copyRow = scrolledTo(element(app.staticTexts, "label BEGINSWITH %@", "Added "), in: app)
        XCTAssertTrue(copyRow.waitForExistence(timeout: timeout))
        copyRow.swipeLeft()
        let deleteCopy = element(app.buttons, "label BEGINSWITH %@", "Delete Copy")
        XCTAssertTrue(deleteCopy.waitForExistence(timeout: timeout))
        deleteCopy.tap()
        let copyAlert = app.alerts["Delete This Copy?"]
        XCTAssertTrue(copyAlert.waitForExistence(timeout: timeout))
        copyAlert.buttons["Delete"].tap()
        XCTAssertTrue(element(app.staticTexts, "label == %@", "Copies, 1").waitForExistence(timeout: timeout),
            "Delete Copy deleted nothing")

        // Delete Group on the last copy empties the collection.
        let deleteGroup = app.buttons["Delete Group"]
        for _ in 0..<6 where !(deleteGroup.exists && deleteGroup.isHittable) {
            app.swipeUp()
        }
        deleteGroup.tap()
        let groupAlert = app.alerts["Delete 1 Copy Of Lightning Bolt?"]
        XCTAssertTrue(groupAlert.waitForExistence(timeout: timeout))
        groupAlert.buttons["Delete"].tap()
        XCTAssertTrue(app.staticTexts["No Cards Yet"].waitForExistence(timeout: timeout), "Delete Group deleted nothing")
        waitForCount(boltRows(app), 0, "Lightning Bolt rows")
    }
}
