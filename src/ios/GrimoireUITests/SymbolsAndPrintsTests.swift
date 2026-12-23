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

    /// Launches the app; `textSize` is a content size category such as
    /// `UICTContentSizeCategoryAccessibilityM`, or nil for the simulator's own.
    @MainActor
    private func launch(textSize: String? = nil) -> XCUIApplication {
        let app = XCUIApplication()
        app.launchEnvironment["GRIMOIRE_UI_TESTING"] = "1"
        if let textSize {
            app.launchArguments += ["-UIPreferredContentSizeCategoryName", textSize]
        }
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
        for _ in 0..<10 where !(row.exists && row.isHittable) {
            app.swipeUp()
        }
        XCTAssertTrue(row.waitForExistence(timeout: timeout), "No print row")
        return (row, String(row.identifier.dropFirst("print ".count)))
    }

    /// The enlarged image viewer's image, showing Lightning Bolt's print `title`.
    @MainActor
    private func enlargedImage(_ app: XCUIApplication, _ title: String) -> XCUIElement {
        element(app.descendants(matching: .any), "identifier == %@ AND label CONTAINS %@",
                "enlarged image", "Lightning Bolt, \(title)")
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
    func testSymbolsReadAsTheirEnglishTextAndSetSymbolsAreHidden() {
        let app = launch()
        openCard(app, "Prodigal Pyromancer")
        let any = app.descendants(matching: .any)
        XCTAssertTrue(element(any, "label == %@", "two generic mana, one red mana").waitForExistence(timeout: timeout))
        XCTAssertTrue(element(any, "label BEGINSWITH %@", "tap this permanent").exists, "No Oracle text read with the tap symbol")

        let (row, title) = firstPrintRow(app)
        let show = row.buttons["show \(title)"]
        XCTAssertTrue(show.exists, "No show button for \(title)")
        XCTAssertTrue(show.label.contains(title), show.label)
        XCTAssertFalse(show.label.contains("SetIcons"), show.label)
        // The set symbol is not read: UI tests still list views hidden from VoiceOver, but
        // without a label, so no image in the row has one, and nothing reads the set's code or
        // its image name.
        XCTAssertGreaterThan(row.images.count, 0, "No set symbol image in \(row.debugDescription)")
        for index in 0..<row.images.count {
            XCTAssertEqual(row.images.element(boundBy: index).label, "", "A labelled image: \(row.debugDescription)")
        }
        for index in 0..<show.images.count {
            XCTAssertEqual(show.images.element(boundBy: index).label, "", "A labelled image: \(show.debugDescription)")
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
        let enlarged = enlargedImage(app, title)
        XCTAssertTrue(enlarged.waitForExistence(timeout: timeout), "No viewer of Lightning Bolt, \(title)")
        let close = app.buttons["Close Enlarged Image"]
        XCTAssertTrue(close.waitForExistence(timeout: timeout))
        close.tap()
        XCTAssertTrue(close.waitForNonExistence(timeout: timeout))

        let addOne = row.buttons["Add \(title)"]
        XCTAssertTrue(addOne.waitForExistence(timeout: timeout))
        addOne.tap()
        XCTAssertTrue(row.staticTexts["Owned: 1"].waitForExistence(timeout: timeout))
    }

    /// Adds one Lightning Bolt, opens its group's Edit Group form, and opens Choose Printing.
    /// Answers the sheet's bar, and the form's printing texts read before it opened, each
    /// `{SET} #{number} · {set name}`.
    @MainActor
    private func openChoosePrinting(_ app: XCUIApplication) -> (sheet: XCUIElement, shown: [String]) {
        openCard(app, "Lightning Bolt")
        let addOne = element(app.buttons, "label MATCHES %@", "^Add [^ ]+ #[^ ]+$")
        for _ in 0..<10 where !(addOne.exists && addOne.isHittable) {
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
        let printing = elements(app.descendants(matching: .any), "label CONTAINS %@ OR value CONTAINS %@", " · ", " · ")
        let shown = (0..<printing.count).flatMap { index -> [String] in
            let element = printing.element(boundBy: index)
            return [element.label, element.value as? String ?? ""]
        }
        choose.tap()

        let sheet = app.navigationBars["Choose Printing"]
        XCTAssertTrue(sheet.waitForExistence(timeout: timeout))
        XCTAssertTrue(elements(app.buttons, "label BEGINSWITH %@", "Image of ").firstMatch.waitForExistence(timeout: timeout))
        return (sheet, shown)
    }

    @MainActor
    func testTappingAChoosePrintingRowsTextChoosesThePrint() throws {
        let app = launch()
        let (sheet, shown) = openChoosePrinting(app)
        let thumbnails = elements(app.buttons, "label BEGINSWITH %@", "Image of ")
        // A print other than the group's, so the form's change shows the choice.
        let titles = (0..<min(thumbnails.count, 10)).map {
            String(thumbnails.element(boundBy: $0).label.dropFirst("Image of ".count))
        }
        let title = try XCTUnwrap(titles.first { title in !shown.contains { $0.contains("\(title) · ") } })
        let thumbnail = app.buttons["Image of \(title)"]
        let rowText = element(app.buttons, "label BEGINSWITH %@", "\(title),")
        XCTAssertTrue(rowText.exists, "No row text for \(title)")

        // The text's button fills the row from the thumbnail to the row's trailing edge, top to
        // bottom, so a tap anywhere outside the thumbnail chooses.
        let cell = app.cells.containing(NSPredicate(format: "label == %@", "Image of \(title)")).firstMatch
        XCTAssertTrue(cell.exists, "No cell holds \(title)")
        XCTAssertGreaterThanOrEqual(rowText.frame.minX, thumbnail.frame.maxX - 1, "\(rowText.frame) overlaps \(thumbnail.frame)")
        XCTAssertLessThanOrEqual(rowText.frame.minX, thumbnail.frame.maxX + 1, "\(rowText.frame) leaves a gap after \(thumbnail.frame)")
        XCTAssertEqual(rowText.frame.maxX, cell.frame.maxX, accuracy: 1, "\(rowText.frame) in \(cell.frame)")
        XCTAssertEqual(rowText.frame.minY, cell.frame.minY, accuracy: 1, "\(rowText.frame) in \(cell.frame)")
        XCTAssertEqual(rowText.frame.maxY, cell.frame.maxY, accuracy: 1, "\(rowText.frame) in \(cell.frame)")

        // The row's thumbnail opens the viewer and chooses nothing.
        thumbnail.tap()
        let enlarged = enlargedImage(app, title)
        XCTAssertTrue(enlarged.waitForExistence(timeout: timeout), "No viewer of Lightning Bolt, \(title)")
        let close = app.buttons["Close Enlarged Image"]
        XCTAssertTrue(close.waitForExistence(timeout: timeout))
        tapBackdrop(app, below: enlarged.frame)
        XCTAssertTrue(close.waitForNonExistence(timeout: timeout))
        XCTAssertTrue(sheet.exists, "The thumbnail chose the print")

        // A tap below the text, beside the thumbnail, chooses.
        rowText.coordinate(withNormalizedOffset: CGVector(dx: 0.9, dy: 0.95)).tap()
        XCTAssertTrue(sheet.waitForNonExistence(timeout: timeout))
        XCTAssertTrue(element(app.descendants(matching: .any), "label CONTAINS %@ OR value CONTAINS %@", "\(title) · ", "\(title) · ")
            .waitForExistence(timeout: timeout), "The form does not show \(title)")
    }

    /// At accessibility text sizes a Choose Printing row puts its thumbnail above its text, as
    /// card detail's print rows do, and the two stay separate buttons.
    @MainActor
    func testChoosePrintingStacksTheThumbnailAtAccessibilitySizes() {
        let app = launch(textSize: "UICTContentSizeCategoryAccessibilityM")
        _ = openChoosePrinting(app)
        let thumbnail = elements(app.buttons, "label BEGINSWITH %@", "Image of ").firstMatch
        let title = String(thumbnail.label.dropFirst("Image of ".count))
        let rowText = element(app.buttons, "label BEGINSWITH %@", "\(title),")
        XCTAssertTrue(rowText.exists, "No row text for \(title)")
        XCTAssertGreaterThanOrEqual(rowText.frame.minY, thumbnail.frame.maxY - 1, "\(rowText.frame) is not below \(thumbnail.frame)")
        XCTAssertLessThanOrEqual(rowText.frame.minX, thumbnail.frame.minX + 1, "\(rowText.frame) is not under \(thumbnail.frame)")
    }

    /// The colour choices show their symbols and are read by their colour names, never as the
    /// symbols' English text.
    @MainActor
    func testTheColourChoicesAreReadByTheirColourNames() {
        let app = launch()
        let search = app.tabBars.buttons["Search"]
        XCTAssertTrue(search.waitForExistence(timeout: timeout))
        search.tap()
        let filters = element(app.buttons, "label BEGINSWITH %@", "Filters")
        XCTAssertTrue(filters.waitForExistence(timeout: timeout))
        filters.tap()
        XCTAssertTrue(app.navigationBars["Filters"].waitForExistence(timeout: timeout))
        let any = app.descendants(matching: .any)
        for name in ["White", "Blue", "Black", "Red", "Green", "Colorless"] {
            let toggle = app.switches[name]
            for _ in 0..<5 where !(toggle.exists && toggle.isHittable) {
                app.swipeUp()
            }
            XCTAssertTrue(toggle.waitForExistence(timeout: timeout), "No switch labelled \(name)")
            // No symbol is read by its English text, such as "one white mana".
            let symbol = element(any, "label CONTAINS[c] %@", " mana")
            XCTAssertFalse(symbol.exists, "An element reads a symbol: \(symbol.debugDescription)")
        }
    }
}
