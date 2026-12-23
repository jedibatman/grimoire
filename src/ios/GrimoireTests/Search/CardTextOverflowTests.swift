// Oracle text never draws over the artist (change improve-ios-card-detail, Decision 3): card
// detail's text, hosted in a window at the screen's scale with no artist, draws nothing but its
// panel for a whole row below the Oracle text's reported bottom; the artist goes below that.
// A row drawn past the height the text reports would leave ink there. The cards come from the
// bundled catalog: the longest Oracle text with a symbol, a long text dense with symbols, a short
// one that starts with a symbol, and two whose last word the layout once dropped onto a row it
// had not counted. The sweep covers 300 to 400 points of content in thirds of a point, every text
// size at the width of an iPhone 15 Pro, and a symbol table that arrives after the card.
import GrimoireData
import SwiftUI
import Testing
import UIKit

@testable import Grimoire

@MainActor
struct CardTextOverflowTests {
    nonisolated static let cardNames = [
        "Baldur's Gate Wilderness", "Greater Morphling", "Prodigal Pyromancer",
        "Emissary Green", "Mirror Mockery",
    ]
    static let artist = "Taurin Clarke"
    static let windowHeight: CGFloat = 852
    static let phoneWidth: CGFloat = 393
    static let textSizes: [UIContentSizeCategory] = [
        .extraSmall, .small, .medium, .large, .extraLarge, .extraExtraLarge, .extraExtraExtraLarge,
        .accessibilityMedium, .accessibilityLarge, .accessibilityExtraLarge, .accessibilityExtraExtraLarge,
        .accessibilityExtraExtraExtraLarge,
    ]

    /// The symbol table the text draws with, given to it as card detail's `load()` does.
    @Observable
    final class TableHolder {
        var table: CatalogSymbolTable
        init(_ table: CatalogSymbolTable) { self.table = table }
    }

    /// Where the text section last said it was, in the window.
    final class Frames {
        var section: CGRect?
        /// The bottom the Oracle text reported: with no artist its panel ends the section.
        var oracleBottom: CGFloat? { section.map { $0.maxY - Padding.panel } }
    }

    /// Card detail's own text in its nesting. The clear line stands for the card image and Add To
    /// Collection, which fill the width: with them the text is offered the whole width and placed
    /// in the narrower one it reported. Without them the stack shrinks to the text and offers it
    /// that width again, which hides a row drawn past the reported height.
    struct Nesting: View {
        let card: CatalogCard
        let holder: TableHolder
        let frames: Frames
        var artist: String?

        private var face: CardDetailModel.Face {
            CardDetailModel.Face(
                name: card.name, manaCost: card.manaCost, typeLine: card.typeLine,
                oracleText: CardDetailModel.trimmedOracleText(card.oracleText))
        }

        var body: some View {
            ScrollView {
                VStack(alignment: .leading, spacing: Spacing.xl) {
                    Color.clear
                        .frame(maxWidth: .infinity)
                        .frame(height: 1)
                    CardTextSection(card: card, faces: [face], table: holder.table, artist: artist)
                        .onGeometryChange(for: CGRect.self) { $0.frame(in: .global) } action: { frames.section = $0 }
                }
                .padding(Padding.panel)
            }
            .background(Color.grimoire.bg)
        }
    }

    /// The bundled cards and symbol table.
    struct Catalog {
        let cards: [CatalogCard]
        let table: CatalogSymbolTable

        static func load() async throws -> Catalog {
            let store = try CatalogStore.bundled()
            let search = CatalogSearch(catalog: store)
            var cards: [CatalogCard] = []
            for name in cardNames {
                let page = try await search.search(text: name, filters: CatalogSearchFilters())
                let row = try #require(page.rows.first { $0.name == name })
                cards.append(try #require(try await store.card(id: row.oracleID)))
            }
            return Catalog(cards: cards, table: try await search.symbolTable())
        }
    }

    /// Hosts text blocks in one window and looks below the Oracle text.
    @MainActor
    final class Stage {
        let window: UIWindow
        private let inkBelow: Double
        /// A row of body text at the hosted text size.
        private(set) var row: CGFloat = 0

        init() throws {
            let scene = try #require(UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }.first)
            window = UIWindow(windowScene: scene)
            window.overrideUserInterfaceStyle = .light
            window.isHidden = false
            let border = UIColor(Color.grimoire.border).resolvedColor(with: UITraitCollection(userInterfaceStyle: .light))
            var (red, green, blue, alpha): (CGFloat, CGFloat, CGFloat, CGFloat) = (0, 0, 0, 0)
            border.getRed(&red, green: &green, blue: &blue, alpha: &alpha)
            inkBelow = Stage.luminance(red, green, blue) - 0.01
        }

        static func luminance(_ red: Double, _ green: Double, _ blue: Double) -> Double {
            func linear(_ value: Double) -> Double {
                value <= 0.04045 ? value / 12.92 : pow((value + 0.055) / 1.055, 2.4)
            }
            return 0.2126 * linear(red) + 0.7152 * linear(green) + 0.0722 * linear(blue)
        }

        func host(_ view: some View, width: CGFloat, textSize: UIContentSizeCategory) {
            window.frame = CGRect(x: 0, y: 0, width: width, height: CardTextOverflowTests.windowHeight)
            let controller = UIHostingController(rootView: view)
            controller.traitOverrides.preferredContentSizeCategory = textSize
            row = UIFont.preferredFont(
                forTextStyle: .body, compatibleWith: UITraitCollection(preferredContentSizeCategory: textSize)).lineHeight
            window.rootViewController = controller
        }

        /// The failure, or nil when nothing but the panel and background lies in the row below the
        /// Oracle text.
        func problem(_ frames: Frames, _ what: String) -> String? {
            settle()
            guard let laidOut = frames.oracleBottom else { return "\(what): no frame" }
            // Bring the row below the text onto the screen, where the window draws it.
            let bottom = laidOut + row + 2 * Spacing.section
            if let scrollView = PrintThumbnailLoadingTests.scrollView(in: window), bottom > window.bounds.maxY {
                let y = scrollView.contentOffset.y + bottom - window.bounds.maxY
                scrollView.setContentOffset(CGPoint(x: 0, y: y), animated: false)
                settle()
            }
            guard let oracle = frames.oracleBottom, oracle + row <= window.bounds.maxY else {
                return "\(what): the row below the text is off the screen"
            }
            if let ink = firstInk(from: oracle + 1, to: oracle + 1 + row) {
                return "\(what): ink \(ink + 1) points below the text's bottom"
            }
            return nil
        }

        func settle() {
            window.setNeedsLayout()
            window.layoutIfNeeded()
            RunLoop.current.run(until: Date())
            window.layoutIfNeeded()
        }

        /// The first row with a pixel darker than the border color, in points below `top`. A row the
        /// window did not draw stays black, so it counts as ink.
        func firstInk(from top: CGFloat, to bottom: CGFloat) -> CGFloat? {
            guard let picture = picture(from: top, to: bottom) else { return 0 }
            for row in 0..<picture.rows {
                for column in 0..<picture.columns {
                    let at = (row * picture.columns + column) * 4
                    let light = Stage.luminance(
                        Double(picture.pixels[at]) / 255, Double(picture.pixels[at + 1]) / 255,
                        Double(picture.pixels[at + 2]) / 255)
                    if light < inkBelow { return CGFloat(row) / window.screen.scale }
                }
            }
            return nil
        }

        struct Picture: Equatable {
            let rows: Int
            let columns: Int
            let pixels: [UInt8]
        }

        /// What the window draws between two heights, at the screen's scale; nil when it cannot.
        func picture(from top: CGFloat, to bottom: CGFloat) -> Picture? {
            let scale = window.screen.scale
            let rows = Int(((bottom - top) * scale).rounded(.down))
            let columns = Int((window.bounds.width * scale).rounded(.down))
            guard rows > 0 else { return nil }
            var pixels = [UInt8](repeating: 0, count: rows * columns * 4)
            let drawn = pixels.withUnsafeMutableBytes { buffer -> Bool in
                guard let context = CGContext(
                    data: buffer.baseAddress, width: columns, height: rows, bitsPerComponent: 8, bytesPerRow: columns * 4,
                    space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
                else { return false }
                context.translateBy(x: 0, y: CGFloat(rows))
                context.scaleBy(x: scale, y: -scale)
                UIGraphicsPushContext(context)
                defer { UIGraphicsPopContext() }
                return window.drawHierarchy(
                    in: window.bounds.offsetBy(dx: 0, dy: -top), afterScreenUpdates: true)
            }
            return drawn ? Picture(rows: rows, columns: columns, pixels: pixels) : nil
        }
    }

    /// The check itself sees text: the Oracle text's own last row has ink, at every size.
    @Test func theCheckSeesInk() async throws {
        let catalog = try await Catalog.load()
        let stage = try Stage()
        defer { stage.window.isHidden = true }
        for size in Self.textSizes {
            let frames = Frames()
            stage.host(Nesting(card: catalog.cards[2], holder: TableHolder(catalog.table), frames: frames),
                       width: Self.phoneWidth, textSize: size)
            #expect(stage.problem(frames, "Prodigal Pyromancer") == nil)
            let oracle = try #require(frames.oracleBottom)
            #expect(stage.firstInk(from: oracle - stage.row, to: oracle) != nil, "\(size.rawValue)")
            await Task.yield()
        }
    }

    @Test func oracleTextNeverReachesTheArtistAtAnyWidth() async throws {
        let catalog = try await Catalog.load()
        let stage = try Stage()
        defer { stage.window.isHidden = true }
        var problems: [String] = []
        for third in 0...300 {
            let content = 300 + CGFloat(third) / 3
            // The cards take turns, shifting by one each point, so each meets every third of a point.
            let card = catalog.cards[(third + third / 3) % catalog.cards.count]
            let frames = Frames()
            stage.host(Nesting(card: card, holder: TableHolder(catalog.table), frames: frames),
                       width: content + 2 * Padding.panel, textSize: .large)
            if let problem = stage.problem(frames, "\(card.name) at \(content) points, large") { problems.append(problem) }
            // Let the other tests on the main actor run between renders.
            await Task.yield()
        }
        #expect(problems.isEmpty, "\(problems.count) of 301:\n\(problems.prefix(20).joined(separator: "\n"))")
    }

    @Test func oracleTextNeverReachesTheArtistAtAnyTextSize() async throws {
        let catalog = try await Catalog.load()
        let stage = try Stage()
        defer { stage.window.isHidden = true }
        for size in Self.textSizes {
            for card in catalog.cards {
                let frames = Frames()
                stage.host(Nesting(card: card, holder: TableHolder(catalog.table), frames: frames),
                           width: Self.phoneWidth, textSize: size)
                let problem = stage.problem(frames, "\(card.name) at \(Self.phoneWidth) points, \(size.rawValue)")
                #expect(problem == nil)
                await Task.yield()
            }
        }
    }

    /// The artist is laid out below everything the Oracle text reported.
    @Test func theArtistIsBelowTheOracleText() async throws {
        let catalog = try await Catalog.load()
        let stage = try Stage()
        defer { stage.window.isHidden = true }
        for size in [UIContentSizeCategory.large, .accessibilityExtraExtraExtraLarge] {
            for card in catalog.cards {
                let without = Frames(), with = Frames()
                stage.host(Nesting(card: card, holder: TableHolder(catalog.table), frames: without),
                           width: Self.phoneWidth, textSize: size)
                stage.settle()
                stage.host(Nesting(card: card, holder: TableHolder(catalog.table), frames: with, artist: Self.artist),
                           width: Self.phoneWidth, textSize: size)
                stage.settle()
                let added = try #require(with.section).height - (try #require(without.section).height)
                let line = UIFont.preferredFont(
                    forTextStyle: .subheadline, compatibleWith: UITraitCollection(preferredContentSizeCategory: size)).lineHeight
                #expect(added >= Spacing.md + line - 1, "\(card.name), \(size.rawValue)")
                await Task.yield()
            }
        }
    }

    @Test func oracleTextNeverReachesTheArtistWhenTheSymbolsArriveLater() async throws {
        let catalog = try await Catalog.load()
        let stage = try Stage()
        defer { stage.window.isHidden = true }
        var redrawn = 0
        for card in catalog.cards {
            let frames = Frames()
            let holder = TableHolder(.empty)
            stage.host(Nesting(card: card, holder: holder, frames: frames), width: Self.phoneWidth, textSize: .large)
            #expect(stage.problem(frames, "\(card.name), no symbols yet") == nil)
            let before = stage.picture(from: 0, to: stage.window.bounds.maxY)
            holder.table = catalog.table
            #expect(stage.problem(frames, "\(card.name), symbols arrived") == nil)
            // The section keeps its width, and mostly its height, so the picture shows the change.
            if card.oracleText?.contains("{") == true {
                #expect(stage.picture(from: 0, to: stage.window.bounds.maxY) != before, "\(card.name): no symbol arrived")
                redrawn += 1
            }
            await Task.yield()
        }
        #expect(redrawn > 0, "no card with a symbol in its text")
    }
}
