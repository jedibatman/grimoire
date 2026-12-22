// The enlarged image viewer, driven as the reader drives it (change improve-ios-image-viewer,
// task 3.1, Decisions 2 to 5, and the spec's "Enlarged Image Viewer On The Phone"): the card
// alone over a shade that closes it, zoomed by pinch and double tap. Each test launches with
// GRIMOIRE_UI_TESTING=1: an empty user database in memory, the real bundled catalog, and no
// network, so the viewer shows the image's placeholder, which zooms like an image.
import XCTest

final class ImageViewerTests: XCTestCase {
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
    private func any(_ app: XCUIApplication, _ identifier: String) -> XCUIElement {
        app.descendants(matching: .any).matching(identifier: identifier).firstMatch
    }

    @MainActor
    private func closeButton(_ app: XCUIApplication) -> XCUIElement {
        app.buttons["Close Enlarged Image"]
    }

    /// Searches for Lightning Bolt and opens its card.
    @MainActor
    private func openCard(_ app: XCUIApplication) {
        let search = app.tabBars.buttons["Search"]
        XCTAssertTrue(search.waitForExistence(timeout: timeout))
        search.tap()
        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: timeout))
        field.tap()
        field.typeText("lightning bolt")
        let row = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", "Lightning Bolt,")).firstMatch
        XCTAssertTrue(row.waitForExistence(timeout: timeout))
        row.tap()
        XCTAssertTrue(any(app, "card image").waitForExistence(timeout: timeout))
    }

    /// Opens Lightning Bolt's image from card detail. Answers the enlarged image and its frame
    /// before any zoom: a zoomed image's frame may be reported scaled.
    @MainActor
    private func openCardImage(_ app: XCUIApplication) -> (image: XCUIElement, frame: CGRect) {
        openCard(app)
        any(app, "card image").tap()
        return viewer(app)
    }

    @MainActor
    private func viewer(_ app: XCUIApplication) -> (image: XCUIElement, frame: CGRect) {
        XCTAssertTrue(closeButton(app).waitForExistence(timeout: timeout), "No Close Enlarged Image button")
        let image = any(app, "enlarged image")
        XCTAssertTrue(image.waitForExistence(timeout: timeout), "No enlarged image")
        XCTAssertTrue(image.label.contains("Lightning Bolt"), "The image reads \(image.label)")
        return (image, image.frame)
    }

    /// Taps the shade halfway between the bottom of `image`, a frame from before any zoom, and
    /// the bottom of the screen.
    @MainActor
    private func tapBackdrop(_ app: XCUIApplication, below image: CGRect) {
        let bottom = app.frame.maxY
        XCTAssertGreaterThan(bottom - image.maxY, 88, "Too little shade below \(image)")
        app.coordinate(withNormalizedOffset: .zero)
            .withOffset(CGVector(dx: image.midX, dy: (image.maxY + bottom) / 2))
            .tap()
    }

    /// The enlarged image's zoom as VoiceOver reads it; empty at 100%.
    @MainActor
    private func zoomValue(_ image: XCUIElement) -> String {
        image.value as? String ?? ""
    }

    /// Waits until the enlarged image's zoom satisfies `matches`.
    @MainActor
    private func waitForZoom(_ image: XCUIElement, _ what: String, _ matches: (String) -> Bool) {
        let deadline = Date(timeIntervalSinceNow: 5)
        while Date() < deadline, !matches(zoomValue(image)) {
            RunLoop.current.run(until: Date(timeIntervalSinceNow: 0.1))
        }
        XCTAssertTrue(matches(zoomValue(image)), "Expected \(what), read \"\(zoomValue(image))\"")
    }

    @MainActor
    private func waitForClose(_ app: XCUIApplication) {
        XCTAssertTrue(closeButton(app).waitForNonExistence(timeout: timeout), "The viewer stayed open")
    }

    @MainActor
    func testTheBackdropClosesTheViewer() {
        let app = launch()
        let (_, frame) = openCardImage(app)
        tapBackdrop(app, below: frame)
        waitForClose(app)
        XCTAssertTrue(any(app, "card image").exists)
    }

    /// The shade closes the viewer to the very edge, below the safe area too.
    @MainActor
    func testTheBackdropClosesTheViewerAtTheScreensEdge() {
        let app = launch()
        let (_, frame) = openCardImage(app)
        app.coordinate(withNormalizedOffset: .zero)
            .withOffset(CGVector(dx: frame.midX, dy: app.frame.maxY - 10))
            .tap()
        waitForClose(app)
    }

    @MainActor
    func testTapsOnTheImageKeepTheViewerOpen() {
        let app = launch()
        let (image, _) = openCardImage(app)
        for offset in [CGVector(dx: 0.5, dy: 0.5), CGVector(dx: 0.05, dy: 0.95)] {
            image.coordinate(withNormalizedOffset: offset).tap()
            RunLoop.current.run(until: Date(timeIntervalSinceNow: 1))
            XCTAssertTrue(closeButton(app).exists, "A tap on the image at \(offset) closed the viewer")
        }
    }

    @MainActor
    func testPinchZoomsAndTheBackdropStillCloses() {
        let app = launch()
        let (image, frame) = openCardImage(app)
        image.pinch(withScale: 3, velocity: 1)
        waitForZoom(image, "a zoom") { $0.hasPrefix("Zoomed to ") }
        tapBackdrop(app, below: frame)
        waitForClose(app)
    }

    @MainActor
    func testDoubleTapZoomsInAndOut() {
        let app = launch()
        let (image, frame) = openCardImage(app)
        let center = app.coordinate(withNormalizedOffset: .zero).withOffset(CGVector(dx: frame.midX, dy: frame.midY))
        center.doubleTap()
        waitForZoom(image, "250%") { $0 == "Zoomed to 250%" }
        center.doubleTap()
        waitForZoom(image, "no zoom") { $0.isEmpty }
    }

    @MainActor
    func testTheCloseButtonCloses() {
        let app = launch()
        let (_, frame) = openCardImage(app)
        let close = closeButton(app)
        XCTAssertGreaterThanOrEqual(close.frame.width, 44)
        XCTAssertGreaterThanOrEqual(close.frame.height, 44)
        XCTAssertLessThanOrEqual(close.frame.maxY, frame.minY, "\(close.frame) covers the image, \(frame)")
        close.tap()
        waitForClose(app)
    }

    /// Command-period stands in for Escape: a UI test's Escape never reaches an app on the
    /// iPhone simulator, and iOS delivers Command-period to the app as Escape.
    @MainActor
    func testTheEscapeKeyCloses() {
        let app = launch()
        _ = openCardImage(app)
        app.typeKey(".", modifierFlags: .command)
        waitForClose(app)
    }

    @MainActor
    func testGroupDetailsImageOpensTheViewer() {
        let app = launch()
        openCard(app)
        app.buttons["Add To Collection"].firstMatch.tap()
        let save = app.navigationBars.buttons["Save"]
        XCTAssertTrue(save.waitForExistence(timeout: timeout))
        save.tap()
        XCTAssertTrue(save.waitForNonExistence(timeout: timeout))
        app.tabBars.buttons["Collection"].tap()
        let group = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", "Lightning Bolt,")).firstMatch
        XCTAssertTrue(group.waitForExistence(timeout: timeout))
        group.tap()
        XCTAssertTrue(app.buttons["Edit Group"].waitForExistence(timeout: timeout))
        any(app, "card image").tap()

        let (_, frame) = viewer(app)
        tapBackdrop(app, below: frame)
        waitForClose(app)
        XCTAssertTrue(app.buttons["Edit Group"].exists)
    }
}
