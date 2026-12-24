// Backups opened from outside, driven as the reader does it (change
// add-ios-collection-portability, Decision 11). Each test launches with GRIMOIRE_UI_TESTING=1: an
// empty user database in memory, the real bundled catalog, and no network.
import XCTest

final class PortabilityUITests: XCTestCase {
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

    /// Opens a backup of one copy from outside the app, as Files does. `XCUIApplication.open`
    /// would start the app again.
    @MainActor
    private func openBackup(_ app: XCUIApplication) throws {
        let copy = #"{"id":"0ab50001-0000-4000-8000-000000000001","game":"other","name":"Sleeve Box","set_code":null,"collector_number":null,"catalog_print_id":null,"finish":"nonfoil","condition":"mint","notes":null,"inserted_at":"2026-06-01T10:00:00Z","updated_at":"2026-06-01T10:00:00Z"}"#
        let start = #"{"format":"grimoire-collection-backup","version":1,"exported_at":"2026-12-08T12:00:00Z","source":"web","account":null,"copies":["#
        let file = FileManager.default.temporaryDirectory.appending(path: "ui-test-\(UUID().uuidString).grimoirebackup")
        try Data("\(start)\n\(copy)\n]}\n".utf8).write(to: file)
        addTeardownBlock { try? FileManager.default.removeItem(at: file) }
        XCUIDevice.shared.system.open(file)
        XCTAssertTrue(app.navigationBars["Import Backup"].waitForExistence(timeout: timeout))
        XCTAssertTrue(app.staticTexts["New"].waitForExistence(timeout: timeout))
    }

    @MainActor
    private func closeImport(_ app: XCUIApplication) {
        app.navigationBars["Import Backup"].buttons["Cancel"].tap()
        XCTAssertTrue(app.navigationBars["Import Backup"].waitForNonExistence(timeout: timeout))
    }

    @MainActor
    private func first(_ query: XCUIElementQuery, _ format: String) -> XCUIElement {
        query.matching(NSPredicate(format: format)).firstMatch
    }

    @MainActor
    func testABackupOpenedOverAFormKeepsWhatWasTyped() throws {
        let app = launch()
        app.tabBars.buttons["Search"].tap()
        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: timeout))
        field.tap()
        field.typeText("lightning bolt")
        let row = first(app.buttons, "label BEGINSWITH 'Lightning Bolt,'")
        XCTAssertTrue(row.waitForExistence(timeout: timeout))
        row.tap()
        let addOne = first(app.buttons, "label MATCHES '^Add [^ ]+ #[^ ]+$'")
        XCTAssertTrue(addOne.waitForExistence(timeout: timeout))
        addOne.tap()
        XCTAssertTrue(first(app.staticTexts, "label BEGINSWITH 'Added 1 Lightning Bolt ('").waitForExistence(timeout: timeout))
        app.tabBars.buttons["Collection"].tap()
        XCTAssertTrue(row.waitForExistence(timeout: timeout))
        row.tap()
        XCTAssertTrue(app.buttons["Edit Group"].waitForExistence(timeout: timeout))
        app.buttons["Edit Group"].tap()
        let notes = first(app.descendants(matching: .any), "placeholderValue == 'Notes'")
        XCTAssertTrue(notes.waitForExistence(timeout: timeout))
        notes.tap()
        notes.typeText("typed before")

        try openBackup(app)
        closeImport(app)
        XCTAssertTrue(app.navigationBars["Edit Group"].exists)
        XCTAssertTrue(first(app.descendants(matching: .any), "value == 'typed before'").exists)
        // The form still works: it saves what was typed.
        app.navigationBars["Edit Group"].buttons["Save"].tap()
        XCTAssertTrue(app.navigationBars["Edit Group"].waitForNonExistence(timeout: timeout))
    }

    @MainActor
    func testABackupOpenedOverAnAlertKeepsTheAlert() throws {
        let app = launch()
        app.tabBars.buttons["Settings"].tap()
        let clear = app.buttons["Clear Usage Log"]
        for _ in 0..<5 where !(clear.exists && clear.isHittable) { app.swipeUp() }
        clear.tap()
        let alert = app.alerts["Clear Usage Log?"]
        XCTAssertTrue(alert.waitForExistence(timeout: timeout))

        try openBackup(app)
        closeImport(app)
        XCTAssertTrue(alert.exists)
        alert.buttons["Cancel"].tap()
        XCTAssertTrue(alert.waitForNonExistence(timeout: timeout))
        // With nothing else on screen, one is swiped away and the next one still shows.
        try openBackup(app)
        // A swipe of the bar alone is too short to close a sheet: drag it down the screen.
        app.navigationBars["Import Backup"].coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.5))
            .press(forDuration: 0.05, thenDragTo: app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.95)))
        XCTAssertTrue(app.navigationBars["Import Backup"].waitForNonExistence(timeout: timeout))
        try openBackup(app)
        closeImport(app)
        app.tabBars.buttons["Collection"].tap()
        XCTAssertTrue(app.staticTexts["No Cards Yet"].waitForExistence(timeout: timeout))   // nothing was imported
    }
}
