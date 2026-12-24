// Card detail, driven as the reader drives it (change improve-ios-card-detail, task 5.1): the
// name and cost in one row, the Oracle text above the artist, legality, and a print's row showing
// that print. Each test launches with GRIMOIRE_UI_TESTING=1: an empty user database in memory,
// the real bundled catalog, and no network.
import XCTest

final class CardDetailTests: XCTestCase {
    private let timeout: TimeInterval = 30
    /// The app's `Padding.panel`, between card detail's content and the window's edge.
    private let margin: CGFloat = 16

    override func setUp() {
        continueAfterFailure = false
    }

    /// Launches the app at the default text size, or at `textSize`, and opens `name`'s card.
    @MainActor
    private func openCard(_ name: String, textSize: String = "UICTContentSizeCategoryL") -> XCUIApplication {
        let app = XCUIApplication()
        app.launchEnvironment["GRIMOIRE_UI_TESTING"] = "1"
        app.launchArguments += ["-UIPreferredContentSizeCategoryName", textSize]
        app.launch()
        XCTAssertTrue(app.wait(for: .runningForeground, timeout: timeout))
        let search = app.tabBars.buttons["Search"]
        XCTAssertTrue(search.waitForExistence(timeout: timeout))
        search.tap()
        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: timeout))
        field.tap()
        field.typeText(name.lowercased())
        let row = matching(app.buttons, "label BEGINSWITH %@", "\(name),").firstMatch
        XCTAssertTrue(row.waitForExistence(timeout: timeout))
        row.tap()
        XCTAssertTrue(app.staticTexts["Prints"].waitForExistence(timeout: timeout))
        return app
    }

    @MainActor
    private func matching(_ query: XCUIElementQuery, _ format: String, _ arguments: String...) -> XCUIElementQuery {
        query.matching(NSPredicate(format: format, argumentArray: arguments))
    }

    /// The elements with `identifier`.
    @MainActor
    private func all(_ app: XCUIApplication, _ identifier: String) -> XCUIElementQuery {
        app.descendants(matching: .any).matching(identifier: identifier)
    }

    /// The one element with `identifier`.
    @MainActor
    private func one(_ app: XCUIApplication, _ identifier: String) -> XCUIElement {
        let found = all(app, identifier)
        XCTAssertTrue(found.firstMatch.waitForExistence(timeout: timeout), "No \(identifier)")
        XCTAssertEqual(found.count, 1, identifier)
        return found.firstMatch
    }

    /// Drags card detail up by `share` of the screen's height, or down by a negative one. At the
    /// default speed the drag ends in a fling, whatever the hold, and moves the content up to about
    /// 185 points more than the finger. A slow one moves it with the finger, less 10 points.
    @MainActor
    private func scroll(_ app: XCUIApplication, by share: CGFloat = 0.3, at speed: XCUIGestureVelocity = .default) {
        let from = app.coordinate(withNormalizedOffset: CGVector(dx: 0.02, dy: 0.5 + share / 2))
        let to = app.coordinate(withNormalizedOffset: CGVector(dx: 0.02, dy: 0.5 - share / 2))
        from.press(forDuration: 0.05, thenDragTo: to, withVelocity: speed, thenHoldForDuration: 0.2)
    }

    /// The heights between the navigation and tab bars.
    @MainActor
    private func openHeights(_ app: XCUIApplication) -> ClosedRange<CGFloat> {
        app.navigationBars.firstMatch.frame.maxY...app.tabBars.firstMatch.frame.minY
    }

    /// The show buttons of the print rows built so far, on screen or not, from the top.
    @MainActor
    private func showButtons(_ app: XCUIApplication) -> [XCUIElement] {
        matching(app.buttons, "identifier BEGINSWITH %@", "show ").allElementsBoundByIndex
    }

    /// The print rows' show buttons whose whole frame is between the navigation and tab bars.
    @MainActor
    private func showButtonsOnScreen(_ app: XCUIApplication) -> [XCUIElement] {
        let open = openHeights(app)
        return showButtons(app).filter { $0.frame.minY >= open.lowerBound && $0.frame.maxY <= open.upperBound }
    }

    /// Scrolls until the shown print's row and the one below it are on screen, and answers their
    /// show buttons. At the larger text sizes one scroll moves further than the two rows have
    /// room to, so scrolling blindly can carry them from below the screen's middle to above its
    /// top. Once both rows are built, each scroll is a slow one that aims them at the middle, up or down.
    @MainActor
    private func shownAndAnother(_ app: XCUIApplication) throws -> (shown: XCUIElement, other: XCUIElement) {
        let open = openHeights(app)
        for _ in 0..<20 {
            let buttons = showButtons(app)
            guard let at = buttons.firstIndex(where: \.isSelected), at + 1 < buttons.count else {
                scroll(app)
                continue
            }
            let top = buttons[at].frame.minY, bottom = buttons[at + 1].frame.maxY
            if top >= open.lowerBound && bottom <= open.upperBound {
                XCTAssertEqual(buttons.filter(\.isSelected).count, 1)
                // By identifier, so each stays the same row as the screen changes.
                return (app.buttons[buttons[at].identifier], app.buttons[buttons[at + 1].identifier])
            }
            let away = ((top + bottom) - (open.lowerBound + open.upperBound)) / 2 / app.frame.height
            scroll(app, by: min(max(away, -0.3), 0.3), at: .slow)
        }
        return try XCTUnwrap(nil, "No shown print row with another below it")
    }

    @MainActor
    private func title(_ show: XCUIElement) -> String { String(show.identifier.dropFirst("show ".count)) }

    @MainActor
    func testNameAndManaCostShareARow() {
        let app = openCard("Lightning Bolt")
        let name = one(app, "card name").frame
        let cost = one(app, "mana cost").frame
        XCTAssertLessThan(max(name.minY, cost.minY), min(name.maxY, cost.maxY), "\(name) and \(cost) share no row")
        XCTAssertGreaterThan(cost.minX, name.maxX)
        XCTAssertEqual(cost.maxX, app.windows.firstMatch.frame.maxX - margin, accuracy: 1)
        XCTAssertEqual(name.minX, margin, accuracy: 1)

        // The Oracle text sits inside its panel, so it starts the panel's padding further in.
        let type = one(app, "type line").frame
        let oracle = one(app, "oracle text").frame
        let artist = one(app, "artist").frame
        XCTAssertEqual(type.minX, name.minX, accuracy: 1)
        XCTAssertEqual(oracle.minX, name.minX + margin, accuracy: 1)
        // The artist's frame starts at its icon's ink, which the symbol insets by under 2 points.
        XCTAssertEqual(artist.minX, name.minX, accuracy: 2)
        XCTAssertGreaterThanOrEqual(type.minY, name.maxY)
        XCTAssertGreaterThanOrEqual(oracle.minY, type.maxY)
        XCTAssertGreaterThanOrEqual(artist.minY, oracle.maxY)
    }

    @MainActor
    func testAMultiFaceCardHasARowPerFace() {
        let app = openCard("Fire // Ice")
        // Inside the scroll view, so not the navigation bar's title.
        let heading = matching(app.scrollViews.staticTexts, "label == %@ AND identifier == %@", "Fire // Ice", "").firstMatch
        XCTAssertTrue(heading.waitForExistence(timeout: timeout))
        XCTAssertEqual(all(app, "card name").count, 0)
        let names = all(app, "face name").allElementsBoundByIndex
        let costs = all(app, "mana cost").allElementsBoundByIndex
        XCTAssertEqual(names.map(\.label), ["Fire", "Ice"])
        XCTAssertEqual(costs.map(\.label), ["one generic mana, one red mana", "one generic mana, one blue mana"])
        for (name, cost) in zip(names.map(\.frame), costs.map(\.frame)) {
            XCTAssertLessThan(max(name.minY, cost.minY), min(name.maxY, cost.maxY), "\(name) and \(cost) share no row")
            XCTAssertGreaterThan(cost.minX, name.maxX)
        }
    }

    @MainActor
    func testTheCostStacksAtAccessibilitySizes() {
        let app = openCard("Prodigal Pyromancer", textSize: "UICTContentSizeCategoryAccessibilityXXXL")
        let name = one(app, "card name").frame
        let cost = one(app, "mana cost").frame
        XCTAssertGreaterThanOrEqual(cost.minY, name.maxY)
        XCTAssertEqual(cost.minX, name.minX, accuracy: 1)
    }

    @MainActor
    func testOracleTextIsAboveTheArtist() {
        let app = openCard("Greater Morphling")
        XCTAssertLessThanOrEqual(one(app, "oracle text").frame.maxY, one(app, "artist").frame.minY)
    }

    @MainActor
    func testLegalityListsTheWebsFormats() {
        let app = openCard("Lightning Bolt")
        XCTAssertTrue(app.staticTexts["Legality"].exists)
        let rows = matching(app.descendants(matching: .any), "identifier BEGINSWITH %@", "legality ").allElementsBoundByIndex
        XCTAssertEqual(rows.sorted { $0.frame.minY < $1.frame.minY }.map(\.identifier), [
            "standard", "alchemy", "pioneer", "historic", "modern", "brawl", "legacy", "timeless", "vintage", "pauper",
            "commander", "penny", "oathbreaker",
        ].map { "legality \($0)" })
        XCTAssertEqual(one(app, "legality modern").label, "Modern, Legal")
        XCTAssertEqual(one(app, "legality standard").label, "Standard, Not legal")
        // The date is the bundled catalog's, which each refresh changes.
        XCTAssertTrue(matching(app.staticTexts, "label MATCHES %@", "Catalog data as of [A-Z][a-z]+ [0-9]+, [0-9]{4}\\.").firstMatch.exists)
    }

    @MainActor
    func testRestrictedAndBanned() {
        let app = openCard("Ancestral Recall")
        XCTAssertEqual(one(app, "legality " + "vintage").label, "Vintage, Restricted")
        XCTAssertEqual(one(app, "legality " + "legacy").label, "Legacy, Banned")
    }

    @MainActor
    func testTappingAPrintRowShowsThatPrint() throws {
        let app = openCard("Lightning Bolt")
        let (shown, other) = try shownAndAnother(app)
        XCTAssertTrue(shown.label.contains("Shown"), shown.label)
        XCTAssertFalse(other.label.contains("Shown"), other.label)
        tapKeepingItsPlace(other)
        XCTAssertTrue(other.isHittable)
        XCTAssertTrue(other.label.contains("Shown"), other.label)
        XCTAssertFalse(shown.isSelected)
        XCTAssertFalse(shown.label.contains("Shown"), shown.label)
    }

    /// At a larger text size the Shown tag takes a line of its own, so the row that loses it, here
    /// above the tapped one, gets shorter. A wide phone gets there one size later than a narrow one.
    @MainActor
    func testTheTappedRowStaysPutAtALargerTextSize() throws {
        for size in ["XXL", "XXXL"] {
            let app = openCard("Lightning Bolt", textSize: "UICTContentSizeCategory\(size)")
            let (shown, other) = try shownAndAnother(app)
            let height = shown.frame.height
            tapKeepingItsPlace(other)
            if shown.frame.height < height { return }
        }
        XCTFail("The row above kept its height at every size, so this tested nothing")
    }

    /// Taps a row's show button, and checks that the row is then the shown one and has not moved.
    @MainActor
    private func tapKeepingItsPlace(_ show: XCUIElement) {
        let before = show.frame
        show.tap()
        let selected = XCTNSPredicateExpectation(predicate: NSPredicate(format: "isSelected == true"), object: show)
        XCTAssertEqual(XCTWaiter().wait(for: [selected], timeout: timeout), .completed)
        XCTAssertEqual(show.frame.minY, before.minY, accuracy: 1, "The tapped row moved")
    }

    /// The artist and Add To Collection at the top are the shown print's.
    @MainActor
    func testTheTopOfTheScreenFollowsTheShownPrint() {
        let app = openCard("Lightning Bolt")
        let artist = one(app, "artist").label
        let title = "PLST #CLB-187"
        let show = app.buttons["show \(title)"]
        for _ in 0..<20 where !showButtonsOnScreen(app).contains(where: { $0.identifier == show.identifier }) {
            scroll(app)
        }
        show.tap()
        let add = app.buttons["Add To Collection"]
        // Clear of the title bar: a button behind the status bar counts as hittable, and its taps are lost.
        let top = app.navigationBars.firstMatch.frame.maxY
        for _ in 0..<20 where add.frame.minY < top {
            scroll(app, by: -0.3)
        }
        XCTAssertEqual(one(app, "artist").label, "Irina Nordsol")
        XCTAssertNotEqual(artist, "Irina Nordsol", "The first print shown has the same artist, so this tested nothing")
        // Only the form reads the card's name and the print's title together.
        let printing = matching(app.staticTexts, "label BEGINSWITH %@ AND label CONTAINS %@", "Lightning Bolt", title).firstMatch
        XCTAssertFalse(printing.exists, "Something else already reads \(title) after the card's name")
        add.tap()
        XCTAssertTrue(app.navigationBars["Add To Collection"].waitForExistence(timeout: timeout))
        XCTAssertTrue(printing.waitForExistence(timeout: timeout), "The form does not name \(title)")
    }

    @MainActor
    func testARowsOwnControlsDoNotShowIt() throws {
        let app = openCard("Lightning Bolt")
        let (_, other) = try shownAndAnother(app)
        let title = title(other)
        let row = one(app, "print \(title)")
        row.buttons["Image of \(title)"].tap()
        let enlarged = matching(
            app.descendants(matching: .any), "identifier == %@ AND label CONTAINS %@", "enlarged image", "Lightning Bolt, \(title)")
        XCTAssertTrue(enlarged.firstMatch.waitForExistence(timeout: timeout), "No viewer of \(title)")
        let close = app.buttons["Close Enlarged Image"]
        XCTAssertTrue(close.waitForExistence(timeout: timeout))
        close.tap()
        XCTAssertTrue(close.waitForNonExistence(timeout: timeout))

        row.buttons["Add \(title)"].tap()
        XCTAssertTrue(row.staticTexts["Owned: 1"].waitForExistence(timeout: timeout))
        XCTAssertFalse(other.isSelected)

        // A long press on the show button opens the row's menu instead.
        other.press(forDuration: 1)
        let add = app.collectionViews.buttons["Add To Collection"]
        XCTAssertTrue(add.waitForExistence(timeout: timeout), "No menu")
        add.tap()
        let form = app.navigationBars["Add To Collection"]
        XCTAssertTrue(form.waitForExistence(timeout: timeout))
        app.buttons["Cancel"].tap()
        XCTAssertTrue(form.waitForNonExistence(timeout: timeout))
        XCTAssertFalse(other.isSelected)
    }
}
