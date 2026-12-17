// Card symbols and print images, driven as the reader drives them (change
// add-ios-symbol-and-print-images, task 5.5, Decisions 4 and 5). Each test launches with
// GRIMOIRE_UI_TESTING=1: an empty user database in memory, the real bundled catalog, and no
// network, so every print thumbnail shows its blank placeholder.
import XCTest

final class SymbolsAndPrintsTests: XCTestCase {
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

    /// Searches for `name` on the Search tab and opens its card.
    @MainActor
    private func openCard(_ app: XCUIApplication, _ name: String) {
        let search = app.tabBars.buttons["Search"]
        XCTAssertTrue(search.waitForExistence(timeout: timeout))
        search.tap()
        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: timeout))
        field.tap()
        field.typeText(name.lowercased())
        let row = element(app.buttons, "label BEGINSWITH %@", "\(name),")
        XCTAssertTrue(row.waitForExistence(timeout: timeout))
        row.tap()
        XCTAssertTrue(app.staticTexts["Prints"].waitForExistence(timeout: timeout))
    }

    /// Card detail's first print row, swiped up to until it is on screen, and its `{SET} #{number}`.
    @MainActor
    private func firstPrintRow(_ app: XCUIApplication) -> (row: XCUIElement, title: String) {
        let row = element(app.descendants(matching: .any), "identifier BEGINSWITH %@", "print ")
        for _ in 0..<5 where !(row.exists && row.isHittable) {
            app.swipeUp()
        }
        XCTAssertTrue(row.waitForExistence(timeout: timeout), "No print row")
        return (row, String(row.identifier.dropFirst("print ".count)))
    }

    @MainActor
    func testSymbolsReadAsTheirEnglishTextAndSetSymbolsAreHidden() {
        let app = launch()
        openCard(app, "Prodigal Pyromancer")
        let any = app.descendants(matching: .any)
        XCTAssertTrue(element(any, "label == %@", "two generic mana, one red mana").waitForExistence(timeout: timeout))
        XCTAssertTrue(element(any, "label BEGINSWITH %@", "tap this permanent").exists, "No Oracle text read with the tap symbol")

        let (row, title) = firstPrintRow(app)
        XCTAssertTrue(row.staticTexts[title].exists)
        // The set symbol is not read: UI tests still list views hidden from VoiceOver, but
        // without a label, so no image in the row has one, and nothing reads the set's code or
        // its image name.
        XCTAssertGreaterThan(row.images.count, 0, "No set symbol image in \(row.debugDescription)")
        for index in 0..<row.images.count {
            XCTAssertEqual(row.images.element(boundBy: index).label, "", "A labelled image: \(row.debugDescription)")
        }
        let setCode = String(title.prefix { $0 != " " })
        XCTAssertFalse(element(any, "label ==[c] %@", setCode).exists, "An element reads \(setCode)")
        XCTAssertFalse(element(any, "label CONTAINS %@", "SetIcons").exists, "An element reads an image name")
    }

    @MainActor
    func testAPrintsImageOpensTheViewerAndAddOneStillAdds() {
        let app = launch()
        openCard(app, "Lightning Bolt")
        let (row, title) = firstPrintRow(app)
        let thumbnail = row.buttons["Image of \(title)"]
        XCTAssertTrue(thumbnail.exists, "No thumbnail for \(title)")
        thumbnail.tap()
        let done = app.navigationBars["Lightning Bolt, \(title)"].buttons["Done"]
        XCTAssertTrue(done.waitForExistence(timeout: timeout), "No viewer titled Lightning Bolt, \(title)")
        done.tap()
        XCTAssertTrue(done.waitForNonExistence(timeout: timeout))

        let addOne = row.buttons["Add One \(title)"]
        XCTAssertTrue(addOne.waitForExistence(timeout: timeout))
        addOne.tap()
        XCTAssertTrue(row.staticTexts["Owned: 1"].waitForExistence(timeout: timeout))
    }

    @MainActor
    func testTappingAChoosePrintingRowsTextChoosesThePrint() throws {
        let app = launch()
        openCard(app, "Lightning Bolt")
        let addOne = element(app.buttons, "label BEGINSWITH %@", "Add One ")
        for _ in 0..<5 where !(addOne.exists && addOne.isHittable) {
            app.swipeUp()
        }
        XCTAssertTrue(addOne.waitForExistence(timeout: timeout))
        addOne.tap()
        XCTAssertTrue(element(app.staticTexts, "label BEGINSWITH %@", "Added 1 Lightning Bolt (").waitForExistence(timeout: timeout))

        app.tabBars.buttons["Collection"].tap()
        let group = element(app.buttons, "label BEGINSWITH %@", "Lightning Bolt,")
        XCTAssertTrue(group.waitForExistence(timeout: timeout))
        group.tap()
        let editGroup = app.buttons["Edit Group"]
        XCTAssertTrue(editGroup.waitForExistence(timeout: timeout))
        editGroup.tap()
        let choose = app.buttons["Choose Printing"]
        XCTAssertTrue(choose.waitForExistence(timeout: timeout))
        // The form's printing reads `{SET} #{number} · {set name}`.
        let printing = elements(app.descendants(matching: .any), "label CONTAINS %@ OR value CONTAINS %@", " · ", " · ")
        let shown = (0..<printing.count).flatMap { index -> [String] in
            let element = printing.element(boundBy: index)
            return [element.label, element.value as? String ?? ""]
        }
        choose.tap()

        let sheet = app.navigationBars["Choose Printing"]
        XCTAssertTrue(sheet.waitForExistence(timeout: timeout))
        let thumbnails = elements(app.buttons, "label BEGINSWITH %@", "Image of ")
        XCTAssertTrue(thumbnails.firstMatch.waitForExistence(timeout: timeout))
        // A print other than the group's, so the form's change shows the choice.
        let titles = (0..<min(thumbnails.count, 10)).map {
            String(thumbnails.element(boundBy: $0).label.dropFirst("Image of ".count))
        }
        let title = try XCTUnwrap(titles.first { title in !shown.contains { $0.contains("\(title) · ") } })

        // The row's thumbnail opens the viewer and chooses nothing.
        app.buttons["Image of \(title)"].tap()
        let done = app.navigationBars["Lightning Bolt, \(title)"].buttons["Done"]
        XCTAssertTrue(done.waitForExistence(timeout: timeout), "No viewer titled Lightning Bolt, \(title)")
        done.tap()
        XCTAssertTrue(done.waitForNonExistence(timeout: timeout))
        XCTAssertTrue(sheet.exists, "The thumbnail chose the print")

        let rowText = element(app.buttons, "label BEGINSWITH %@", "\(title),")
        XCTAssertTrue(rowText.exists, "No row text for \(title)")
        rowText.tap()
        XCTAssertTrue(sheet.waitForNonExistence(timeout: timeout))
        XCTAssertTrue(element(app.descendants(matching: .any), "label CONTAINS %@ OR value CONTAINS %@", "\(title) · ", "\(title) · ")
            .waitForExistence(timeout: timeout), "The form does not show \(title)")
    }
}
