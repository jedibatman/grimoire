// The shell, driven as the reader drives it (design, Decision 12 and Interfaces, "App
// Model"). Each test launches with GRIMOIRE_UI_TESTING=1, so the app starts on Collection
// with an empty user database and usage log in memory and the real bundled catalog.
import XCTest

final class ShellTests: XCTestCase {
    private let timeout: TimeInterval = 30

    override func setUp() {
        continueAfterFailure = false
    }

    @MainActor
    private func launch(environment: [String: String] = [:]) -> XCUIApplication {
        let app = XCUIApplication()
        app.launchEnvironment["GRIMOIRE_UI_TESTING"] = "1"
        app.launchEnvironment.merge(environment) { $1 }
        app.launch()
        XCTAssertTrue(app.wait(for: .runningForeground, timeout: timeout))
        return app
    }

    @MainActor
    private func tab(_ app: XCUIApplication, _ title: String) -> XCUIElement {
        app.tabBars.buttons[title]
    }

    @MainActor
    private func openSettings(_ app: XCUIApplication) -> XCUIElement {
        let settings = tab(app, "Settings")
        XCTAssertTrue(settings.waitForExistence(timeout: timeout))
        settings.tap()
        let count = app.descendants(matching: .any)["usage-log-count"]
        XCTAssertTrue(count.waitForExistence(timeout: timeout))
        return count
    }

    /// `element` after swiping Settings up until it is on screen: the list builds only the
    /// rows it shows, and change add-ios-catalog-and-collection's sections push the lower ones down.
    @MainActor
    private func scrolledTo(_ element: XCUIElement, in app: XCUIApplication) -> XCUIElement {
        for _ in 0..<5 where !(element.exists && element.isHittable) {
            app.swipeUp()
        }
        return element
    }

    @MainActor
    private func waitForValue(_ element: XCUIElement, _ value: String) {
        let expectation = XCTNSPredicateExpectation(predicate: NSPredicate(format: "value == %@", value), object: element)
        let result = XCTWaiter().wait(for: [expectation], timeout: timeout)
        XCTAssertEqual(result, .completed, "usage-log-count is \(String(describing: element.value)), expected \(value)")
    }

    /// catalog_updated (the in-memory user database has recorded no catalog), exactly one
    /// app_opened, and tab_selected. A later change that records during a cold launch or on a
    /// tab selection updates this count in the same change.
    private static let eventsAfterColdLaunchAndSettingsTap = "3"

    @MainActor
    func testColdLaunchStartsOnCollectionAndCountsItsEvents() {
        let app = launch()
        let collection = tab(app, "Collection")
        XCTAssertTrue(collection.waitForExistence(timeout: timeout))
        XCTAssertTrue(collection.isSelected)
        let count = openSettings(app)
        waitForValue(count, Self.eventsAfterColdLaunchAndSettingsTap)
        // Exactly: no late event raises it after a short settle.
        Thread.sleep(forTimeInterval: 2)
        XCTAssertEqual(count.value as? String, Self.eventsAfterColdLaunchAndSettingsTap)
    }

    @MainActor
    func testFourTabsInOrder() {
        let app = launch()
        XCTAssertTrue(tab(app, "Settings").waitForExistence(timeout: timeout))
        let titles = ["Collection", "Search", "Scan", "Settings"]
        let buttons = titles.map { tab(app, $0) }
        for (title, button) in zip(titles, buttons) {
            XCTAssertTrue(button.exists, "No \(title) tab")
        }
        let positions = buttons.map(\.frame.midX)
        XCTAssertEqual(positions, positions.sorted(), "The tabs are not in the order \(titles)")
    }

    @MainActor
    func testSettingsShowsTheBundledCatalog() throws {
        let app = launch()
        _ = openSettings(app)
        for label in ["Card Data From", "Prices From", "Cards", "Printings", "Sets"] {
            XCTAssertTrue(app.staticTexts[label].waitForExistence(timeout: timeout), "No \(label) row")
        }
        // The manifest pnpm ios:catalog wrote, the one the "Bundle Catalog" phase copied.
        let manifestURL = URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent().deletingLastPathComponent()
            .appending(path: "Build/catalog-manifest.json")
        let manifest = try XCTUnwrap(
            try JSONSerialization.jsonObject(with: Data(contentsOf: manifestURL)) as? [String: Any])
        let counts = try XCTUnwrap(manifest["counts"] as? [String: Any])
        let prints = try XCTUnwrap(counts["prints"] as? Int)
        let printings = app.staticTexts.matching(
            NSPredicate(format: "label BEGINSWITH %@ AND label ENDSWITH %@", "Printings", prints.formatted()))
        XCTAssertTrue(printings.firstMatch.exists, "No Printings value \(prints.formatted())")
    }

    @MainActor
    func testAboutShowsTheFanContentPolicyNotice() {
        let app = launch()
        _ = openSettings(app)
        scrolledTo(app.buttons["About Grimoire"], in: app).tap()
        let notice = app.staticTexts.matching(NSPredicate(format: "label BEGINSWITH %@", "Grimoire is unofficial Fan Content"))
        XCTAssertTrue(notice.firstMatch.waitForExistence(timeout: timeout))
    }

    @MainActor
    func testCancellingClearKeepsTheCount() {
        let app = launch()
        let count = openSettings(app)
        waitForValue(count, Self.eventsAfterColdLaunchAndSettingsTap)
        scrolledTo(app.buttons["Clear Usage Log"], in: app).tap()
        let alert = app.alerts["Clear Usage Log?"]
        XCTAssertTrue(alert.waitForExistence(timeout: timeout))
        alert.buttons["Cancel"].tap()
        XCTAssertTrue(alert.waitForNonExistence(timeout: timeout))
        waitForValue(count, Self.eventsAfterColdLaunchAndSettingsTap)
    }

    @MainActor
    func testConfirmingClearStatesTheCountClearsTheLogAndRecordsTheClear() {
        let app = launch()
        let count = openSettings(app)
        waitForValue(count, Self.eventsAfterColdLaunchAndSettingsTap)
        scrolledTo(app.buttons["Clear Usage Log"], in: app).tap()
        let alert = app.alerts["Clear Usage Log?"]
        XCTAssertTrue(alert.waitForExistence(timeout: timeout))
        XCTAssertTrue(alert.staticTexts["This deletes 3 events from this iPhone."].exists)
        alert.buttons["Clear Usage Log"].tap()
        XCTAssertTrue(alert.waitForNonExistence(timeout: timeout))
        waitForValue(count, "1")                             // usage_log_cleared alone
    }

    @MainActor
    func testAFailedExportShowsItsMessageAndOffersNothing() {
        // A path under /dev/null cannot be a folder, so the export cannot be written.
        let app = launch(environment: ["GRIMOIRE_UI_TESTING_EXPORT_DIRECTORY": "/dev/null/exports"])
        let count = openSettings(app)
        waitForValue(count, Self.eventsAfterColdLaunchAndSettingsTap)
        app.buttons["Export Usage Log"].tap()
        let alert = app.alerts["The usage log could not be exported."]
        XCTAssertTrue(alert.waitForExistence(timeout: timeout))
        XCTAssertFalse(app.otherElements["ActivityListView"].exists, "A share sheet was offered")
        alert.buttons["OK"].tap()
        XCTAssertTrue(alert.waitForNonExistence(timeout: timeout))
        waitForValue(count, Self.eventsAfterColdLaunchAndSettingsTap)   // no export_done
    }

    @MainActor
    func testExportOffersTheWrittenFileAndRecordsTheExport() {
        let app = launch()
        let count = openSettings(app)
        waitForValue(count, Self.eventsAfterColdLaunchAndSettingsTap)
        app.buttons["Export Usage Log"].tap()
        let shareSheet = app.otherElements["ActivityListView"]
        XCTAssertTrue(shareSheet.waitForExistence(timeout: timeout))
        XCTAssertFalse(app.alerts["The usage log could not be exported."].exists)
        dismissShareSheet(app)
        XCTAssertTrue(shareSheet.waitForNonExistence(timeout: timeout))
        waitForValue(count, "4")                             // export_done, recorded once the file was written
    }

    /// Closes the share sheet. Its actions load after the sheet appears, and a tap on Close
    /// before then can be lost, so this waits for an action and a hittable Close, and taps
    /// again if the sheet stays.
    @MainActor
    private func dismissShareSheet(_ app: XCUIApplication) {
        let sheet = app.otherElements["ActivityListView"]
        let close = app.buttons["header.closeButton"]
        XCTAssertTrue(sheet.descendants(matching: .any)["Copy"].waitForExistence(timeout: timeout))
        let hittable = XCTNSPredicateExpectation(predicate: NSPredicate(format: "isHittable == true"), object: close)
        XCTAssertEqual(XCTWaiter.wait(for: [hittable], timeout: timeout), .completed)
        for _ in 0..<3 {
            close.tap()
            if sheet.waitForNonExistence(timeout: 5) { return }
        }
    }
}
