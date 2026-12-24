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

    /// Opens a backup of the copies numbered `copies`, one by default, from outside the app, as
    /// Files does. `XCUIApplication.open` would start the app again.
    @MainActor
    private func openBackup(_ app: XCUIApplication, copies: ClosedRange<Int> = 1...1, name: String = "Sleeve Box") throws {
        let rows = copies.map { number in
            let id = String(format: "0ab50001-0000-4000-8000-%012d", number)
            return #"{"id":"\#(id)","game":"other","name":"\#(name)","set_code":null,"collector_number":null,"catalog_print_id":null,"finish":"nonfoil","condition":"mint","notes":null,"inserted_at":"2026-06-01T10:00:00Z","updated_at":"2026-06-01T10:00:00Z"}"#
        }
        let start = #"{"format":"grimoire-collection-backup","version":1,"exported_at":"2026-12-08T12:00:00Z","source":"web","account":null,"copies":["#
        let file = FileManager.default.temporaryDirectory.appending(path: "ui-test-\(UUID().uuidString).grimoirebackup")
        try Data("\(start)\n\(rows.joined(separator: ",\n"))\n]}\n".utf8).write(to: file)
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

    /// Merges a backup of 4 copies and opens Edit Group on their group.
    @MainActor
    private func editImportedGroup(_ app: XCUIApplication) throws {
        try openBackup(app, copies: 1...4)
        app.buttons["Import 4 Copies"].tap()
        let row = first(app.buttons, "label BEGINSWITH 'Sleeve Box'")
        XCTAssertTrue(row.waitForExistence(timeout: timeout))
        XCTAssertTrue(app.navigationBars["Import Backup"].waitForNonExistence(timeout: timeout))
        row.tap()
        XCTAssertTrue(app.buttons["Edit Group"].waitForExistence(timeout: timeout))
        app.buttons["Edit Group"].tap()
        XCTAssertTrue(app.navigationBars["Edit Group"].waitForExistence(timeout: timeout))
    }

    @MainActor
    func testAMergeUnderAnOpenFormIsNotUndoneBySavingIt() throws {
        let app = launch()
        try editImportedGroup(app)
        let notes = first(app.descendants(matching: .any), "placeholderValue == 'Notes'")
        notes.tap()
        notes.typeText("typed before")

        try openBackup(app, copies: 5...14)
        app.buttons["Import 10 Copies"].tap()
        XCTAssertTrue(app.navigationBars["Import Backup"].waitForNonExistence(timeout: timeout))
        let save = app.navigationBars["Edit Group"].buttons["Save"]
        save.tap()
        let notice = app.staticTexts.matching(
            NSPredicate(format: "label == 'This group changed while you were editing. Check it, then save again.'"))
        XCTAssertTrue(notice.firstMatch.waitForExistence(timeout: timeout))
        // The tab's host shows it too, under the form: the one in the form is what the reader sees.
        XCTAssertTrue(notice.allElementsBoundByIndex.contains { $0.isHittable }, "The notice is covered")
        XCTAssertTrue(app.navigationBars["Edit Group"].exists)
        XCTAssertTrue(first(app.descendants(matching: .any), "value == 'typed before'").exists)
        XCTAssertTrue(first(app.steppers, "label CONTAINS '14' OR value CONTAINS '14'").exists)

        save.tap()
        XCTAssertTrue(app.navigationBars["Edit Group"].waitForNonExistence(timeout: timeout))
        XCTAssertTrue(first(app.staticTexts, "label == 'Copies, 14'").waitForExistence(timeout: timeout))
        XCTAssertTrue(app.staticTexts["typed before"].exists)
    }

    @MainActor
    func testAReplaceThatDeletesTheGroupClosesItsFormAndScreen() throws {
        let app = launch()
        try editImportedGroup(app)
        try openBackup(app, copies: 20...20, name: "Deck Box")
        app.buttons["Replace"].tap()
        let replace = app.buttons["Replace Collection"]
        XCTAssertTrue(replace.waitForExistence(timeout: timeout))
        replace.tap()
        let alert = app.alerts["Replace Your Collection?"]
        XCTAssertTrue(alert.waitForExistence(timeout: timeout))
        alert.buttons["Replace Collection"].tap()
        XCTAssertTrue(app.staticTexts["Sleeve Box is no longer in your collection."].waitForExistence(timeout: timeout))
        XCTAssertTrue(app.navigationBars["Import Backup"].waitForNonExistence(timeout: timeout))
        XCTAssertTrue(app.navigationBars["Edit Group"].waitForNonExistence(timeout: timeout))
        XCTAssertTrue(app.navigationBars["Collection"].waitForExistence(timeout: timeout))
        XCTAssertTrue(first(app.buttons, "label BEGINSWITH 'Deck Box'").waitForExistence(timeout: timeout))
        XCTAssertFalse(first(app.buttons, "label BEGINSWITH 'Sleeve Box'").exists)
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

    // MARK: The Import And Export screen

    @MainActor
    private func assertScreen(_ app: XCUIApplication, line: UInt = #line) {
        XCTAssertTrue(app.navigationBars["Import And Export"].waitForExistence(timeout: timeout), line: line)
        for section in ["Backup", "ManaBox", "For The Recognition Lab"] {
            XCTAssertTrue(app.staticTexts[section].waitForExistence(timeout: timeout), "No \(section) section", line: line)
        }
        for row in ["Export Backup", "Import Backup", "Import ManaBox CSV", "Export Usage Log"] {
            let button = app.buttons[row]
            XCTAssertTrue(button.exists, "No \(row) row", line: line)
            XCTAssertTrue(button.isEnabled, "\(row) is disabled", line: line)
            XCTAssertGreaterThanOrEqual(button.frame.height, 44, row, line: line)
        }
        XCTAssertFalse(app.buttons["Share Backup"].exists, line: line)
    }

    @MainActor
    private func addLightningBolt(_ app: XCUIApplication) {
        app.navigationBars["Collection"].buttons["Add"].tap()
        let field = app.textFields["Card Name"]
        XCTAssertTrue(field.waitForExistence(timeout: timeout))
        field.typeText("bolt\n")
        XCTAssertTrue(first(app.buttons, "label CONTAINS 'Owned: 1'").waitForExistence(timeout: timeout), "Nothing was added")
        app.navigationBars["Add Cards"].buttons["Done"].tap()
    }

    @MainActor
    func testSettingsOpensImportAndExport() {
        let app = launch()
        app.tabBars.buttons["Settings"].tap()
        let row = app.buttons["Import And Export"]
        for _ in 0..<5 where !(row.exists && row.isHittable) { app.swipeUp() }
        XCTAssertTrue(app.staticTexts["Data"].exists)
        row.tap()
        assertScreen(app)
    }

    @MainActor
    func testTheCollectionOpensImportAndExportEmptyAndWithCopies() {
        let app = launch()
        let bar = app.navigationBars["Collection"]
        let importCards = app.buttons["Import Cards"]
        XCTAssertTrue(importCards.waitForExistence(timeout: timeout))
        XCTAssertGreaterThanOrEqual(importCards.frame.height, 44)
        XCTAssertFalse(bar.buttons["Sort"].exists)
        importCards.tap()
        assertScreen(app)
        app.navigationBars["Import And Export"].buttons.firstMatch.tap()

        // The menu of an empty collection holds the item alone.
        let menu = bar.buttons["Import And Export"]
        XCTAssertTrue(menu.waitForExistence(timeout: timeout))
        menu.tap()
        let item = first(app.collectionViews.buttons, "label == 'Import And Export'")
        XCTAssertTrue(item.waitForExistence(timeout: timeout))
        XCTAssertFalse(app.buttons["Name"].exists)
        item.tap()
        assertScreen(app)
        app.navigationBars["Import And Export"].buttons.firstMatch.tap()

        XCTAssertTrue(bar.waitForExistence(timeout: timeout))
        addLightningBolt(app)
        let sort = bar.buttons["Sort"]
        XCTAssertTrue(sort.waitForExistence(timeout: timeout))
        sort.tap()
        XCTAssertTrue(app.buttons["Name"].waitForExistence(timeout: timeout))
        app.buttons["Import And Export"].tap()
        assertScreen(app)
    }

    @MainActor
    func testExportBackupOffersAFile() {
        let app = launch()
        app.buttons["Import Cards"].tap()
        assertScreen(app)
        app.buttons["Export Backup"].tap()
        let cancel = first(app.buttons, "label IN {'Cancel', 'Close'}")
        XCTAssertTrue(cancel.waitForExistence(timeout: timeout), "No file exporter")
        cancel.tap()
        XCTAssertTrue(app.staticTexts["Exported 0 copies."].waitForExistence(timeout: timeout))
        let share = first(app.buttons, "label BEGINSWITH 'Share Backup'")
        XCTAssertTrue(share.waitForExistence(timeout: timeout))
        XCTAssertTrue(share.label.contains(".grimoirebackup"), share.label)
        XCTAssertGreaterThanOrEqual(share.frame.height, 44)
    }

    @MainActor
    func testABackupIsMergedAndThenReplaces() throws {
        let app = launch()
        try openBackup(app)
        app.buttons["Import 1 Copy"].tap()
        XCTAssertTrue(app.staticTexts["Backup merged: 1 added, 0 updated."].waitForExistence(timeout: timeout))
        XCTAssertTrue(first(app.buttons, "label BEGINSWITH 'Sleeve Box'").waitForExistence(timeout: timeout))

        // The file opened next covers the app, but not the word of the import before it.
        try openBackup(app)
        XCTAssertTrue(app.staticTexts["Everything in this backup is already in your collection."].exists)
        XCTAssertFalse(app.buttons["Import 0 Copies"].isEnabled)
        app.buttons["Replace"].tap()
        let replace = app.buttons["Replace Collection"]
        XCTAssertTrue(replace.waitForExistence(timeout: timeout))
        replace.tap()
        let alert = app.alerts["Replace Your Collection?"]
        XCTAssertTrue(alert.waitForExistence(timeout: timeout))
        alert.buttons["Cancel"].tap()
        XCTAssertTrue(alert.waitForNonExistence(timeout: timeout))
        replace.tap()
        XCTAssertTrue(alert.waitForExistence(timeout: timeout))
        alert.buttons["Replace Collection"].tap()
        XCTAssertTrue(
            app.staticTexts["Collection replaced: 0 added, 0 updated, 0 deleted."].waitForExistence(timeout: timeout))
        XCTAssertTrue(app.navigationBars["Import Backup"].waitForNonExistence(timeout: timeout))
    }
}
