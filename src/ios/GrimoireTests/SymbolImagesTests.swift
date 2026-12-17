// Every bundled symbol image draws (change add-ios-symbol-and-print-images, task 5.4): for each
// symbol in the bundled catalog's list and each set with an icon, the image name follows the
// rule `pnpm ios:symbols` wrote the images by, the app bundle holds the image, and drawing it into
// a 32-point square leaves at least one pixel that is not clear.
import Foundation
import GRDB
import GrimoireData
import Testing
import UIKit

@testable import Grimoire

@MainActor
struct SymbolImagesTests {
    static let side = 32

    /// Whether the app bundle holds `name` and it draws a pixel that is not clear.
    static func draws(_ name: String) -> Bool {
        guard let image = UIImage(named: name, in: .main, compatibleWith: nil) else { return false }
        return hasVisiblePixel(image)
    }

    /// Draws `image` into a clear 32 by 32 bitmap and looks for a pixel with alpha above zero.
    static func hasVisiblePixel(_ image: UIImage) -> Bool {
        var pixels = [UInt8](repeating: 0, count: side * side * 4)
        let drawn = pixels.withUnsafeMutableBytes { buffer -> Bool in
            guard let context = CGContext(
                data: buffer.baseAddress, width: side, height: side, bitsPerComponent: 8, bytesPerRow: side * 4,
                space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
            else { return false }
            UIGraphicsPushContext(context)
            image.draw(in: CGRect(x: 0, y: 0, width: side, height: side))
            UIGraphicsPopContext()
            return true
        }
        return drawn && stride(from: 3, to: pixels.count, by: 4).contains { pixels[$0] > 0 }
    }

    @Test func everyCardSymbolDrawsItsBundledImage() async throws {
        let store = try CatalogStore.bundled()
        let rows = try await store.database.read { db in
            try Row.fetchAll(db, sql: "SELECT symbol, svg_uri FROM symbols ORDER BY symbol").map { row -> (String, String?) in
                (row["symbol"], row["svg_uri"])
            }
        }
        let table = try await CatalogSearch(catalog: store).symbolTable()
        #expect(!rows.isEmpty)
        for (symbol, svgURI) in rows {
            let name = SymbolImageName.cardSymbol(svgURI: svgURI)
            #expect(name != nil, "\(symbol) has no image name")
            guard let name else { continue }
            #expect(table.symbol(symbol)?.imageName == name, "\(symbol)")
            #expect(Self.draws(name), "\(symbol): \(name) is not in the bundle or draws nothing")
        }
    }

    @Test func everySetWithAnIconDrawsItsBundledImage() async throws {
        let store = try CatalogStore.bundled()
        let rows = try await store.database.read { db in
            try Row.fetchAll(db, sql: "SELECT code, icon_svg_uri FROM sets WHERE icon_svg_uri IS NOT NULL ORDER BY code")
                .map { row -> (String, String) in (row["code"], row["icon_svg_uri"]) }
        }
        let table = try await CatalogSearch(catalog: store).symbolTable()
        #expect(!rows.isEmpty)
        var checked: [String: Bool] = [:]
        for (code, iconURI) in rows {
            let name = SymbolImageName.setIcon(svgURI: iconURI)
            #expect(name != nil, "\(code) has no image name")
            guard let name else { continue }
            #expect(table.setImageName(for: code) == name, "\(code)")
            #expect(SetSymbol.imageName(setCode: code, table: table) == name, "\(code)")
            if checked[name] == nil { checked[name] = Self.draws(name) }
            #expect(checked[name] == true, "\(code): \(name) is not in the bundle or draws nothing")
        }
    }

    /// The check itself fails for a name the bundle lacks and for an image with no visible pixel.
    @Test func aMissingOrClearImageFailsTheCheck() {
        #expect(!Self.draws("CardSymbols/NOT_A_SYMBOL"))
        let clear = UIGraphicsImageRenderer(size: CGSize(width: 8, height: 8)).image { _ in }
        #expect(!Self.hasVisiblePixel(clear))
    }
}
