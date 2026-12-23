// Every bundled symbol image draws (change add-ios-symbol-and-print-images, task 5.4): for each
// symbol in the bundled catalog's list and each set with an icon, the image name follows the
// rule `pnpm ios:symbols` wrote the images by, the app bundle holds the image, and drawing it into
// a 32-point square leaves at least one pixel that is not clear. Every card symbol, drawn as the
// app draws it in dark mode, has a pixel that stands out from the dark background.
import Foundation
import GRDB
import GrimoireData
import SwiftUI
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

    /// WCAG's contrast ratio between two relative luminances.
    static func contrast(_ first: Double, _ second: Double) -> Double {
        (max(first, second) + 0.05) / (min(first, second) + 0.05)
    }

    /// WCAG's relative luminance of an sRGB colour with components from 0 to 1.
    static func luminance(red: Double, green: Double, blue: Double) -> Double {
        func linear(_ channel: Double) -> Double {
            channel <= 0.04045 ? channel / 12.92 : pow((channel + 0.055) / 1.055, 2.4)
        }
        return 0.2126 * linear(red) + 0.7152 * linear(green) + 0.0722 * linear(blue)
    }

    /// The app's background colour in dark mode, as sRGB components from 0 to 1.
    static func darkBackground() throws -> (red: Double, green: Double, blue: Double) {
        let dark = UITraitCollection(userInterfaceStyle: .dark)
        let background = try #require(UIColor(named: "Grimoire/bg", in: .main, compatibleWith: dark)).resolvedColor(with: dark)
        var red: CGFloat = 0, green: CGFloat = 0, blue: CGFloat = 0, alpha: CGFloat = 0
        #expect(background.getRed(&red, green: &green, blue: &blue, alpha: &alpha))
        return (red, green, blue)
    }

    /// The sRGB pixels of `image`, four premultiplied bytes each: red, green, blue, alpha.
    static func pixels(of image: CGImage) throws -> [UInt8] {
        let width = image.width, height = image.height
        let space = try #require(CGColorSpace(name: CGColorSpace.sRGB))
        var pixels = [UInt8](repeating: 0, count: width * height * 4)
        let drawn = pixels.withUnsafeMutableBytes { buffer -> Bool in
            guard let context = CGContext(
                data: buffer.baseAddress, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width * 4,
                space: space, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
            else { return false }
            context.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
            return true
        }
        #expect(drawn)
        return pixels
    }

    /// The highest contrast against the dark background of any pixel of `symbol`, drawn by
    /// `SymbolImage` in dark mode at three times its point size and laid over that background.
    static func bestDarkContrast(_ symbol: String, table: CatalogSymbolTable) throws -> Double {
        let renderer = ImageRenderer(
            content: SymbolImage(symbol, table: table)
                .environment(\.colorScheme, .dark)
                .environment(\.dynamicTypeSize, .large))
        renderer.scale = 3
        let pixels = try pixels(of: try #require(renderer.cgImage, "\(symbol) did not render"))
        let background = try darkBackground()
        let backgroundLuminance = luminance(red: background.red, green: background.green, blue: background.blue)
        var best = 1.0
        for offset in stride(from: 0, to: pixels.count, by: 4) where pixels[offset + 3] > 0 {
            // The pixels are premultiplied, so laying one over the background adds the
            // background's share that its alpha leaves.
            let cover = 1 - Double(pixels[offset + 3]) / 255
            let pixel = luminance(
                red: Double(pixels[offset]) / 255 + background.red * cover,
                green: Double(pixels[offset + 1]) / 255 + background.green * cover,
                blue: Double(pixels[offset + 2]) / 255 + background.blue * cover)
            best = max(best, contrast(pixel, backgroundLuminance))
        }
        return best
    }

    /// A symbol drawn only in black, such as `{D}` or `{CHAOS}`, would vanish on the dark
    /// background; the app tints those with its strong text colour. A pixel of each symbol,
    /// laid over the background, reaches WCAG's 3:1 for graphics.
    @Test func everyCardSymbolStandsOutInDarkMode() async throws {
        let store = try CatalogStore.bundled()
        let symbols = try await store.database.read { db in
            try String.fetchAll(db, sql: "SELECT symbol FROM symbols ORDER BY symbol")
        }
        let table = try await CatalogSearch(catalog: store).symbolTable()
        #expect(!symbols.isEmpty)
        for symbol in symbols {
            let best = try Self.bestDarkContrast(symbol, table: table)
            #expect(best >= 3, "\(symbol): its best pixel is \(best):1 against the dark background")
        }
    }

    /// The mana cost `{2}{R}` and the tap symbol draw their bundled images, not capsules.
    @Test func aManaCostAndTheTapSymbolDrawImages() async throws {
        let table = try await CatalogSearch(catalog: try CatalogStore.bundled()).symbolTable()
        #expect(SymbolText.renderings("{2}{R}", table: table) == [.image("CardSymbols/2"), .image("CardSymbols/R")])
        #expect(SymbolText.renderings("{T}: This deals 1 damage to any target.", table: table) == [.image("CardSymbols/T")])
    }

    @Test func theContrastCheckFailsForABlackImage() throws {
        let color = try Self.darkBackground()
        let background = Self.luminance(red: color.red, green: color.green, blue: color.blue)
        #expect(Self.contrast(Self.luminance(red: 0, green: 0, blue: 0), background) < 3)
        #expect(Self.contrast(Self.luminance(red: 1, green: 1, blue: 1), background) >= 3)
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

    /// The palette names, among the three tints and the badge's text colour, that some fully
    /// opaque pixel of the m10 set symbol matches within 3 of 255 per channel. Edge pixels
    /// blended with the badge are opaque too, but no such blend comes that close to another of
    /// these colours.
    static func coloursDrawn(rarity: String?, table: CatalogSymbolTable, scheme: ColorScheme) throws -> Set<String> {
        let renderer = ImageRenderer(
            content: SetSymbol(setCode: "m10", table: table, rarity: rarity).environment(\.colorScheme, scheme))
        renderer.scale = 3
        let pixels = try pixels(of: try #require(renderer.cgImage, "the set symbol did not render"))
        let traits = UITraitCollection(userInterfaceStyle: scheme == .dark ? .dark : .light)
        var found: Set<String> = []
        for name in ["rarityUncommon", "rarityRare", "rarityMythic", "setBadgeText"] {
            let colour = try #require(UIColor(named: "Grimoire/\(name)", in: .main, compatibleWith: traits))
                .resolvedColor(with: traits)
            var red: CGFloat = 0, green: CGFloat = 0, blue: CGFloat = 0, alpha: CGFloat = 0
            #expect(colour.getRed(&red, green: &green, blue: &blue, alpha: &alpha))
            let wanted = [red, green, blue].map { Int(($0 * 255).rounded()) }
            let matches = stride(from: 0, to: pixels.count, by: 4).contains { offset in
                pixels[offset + 3] == 255 && (0..<3).allSatisfy { abs(Int(pixels[offset + $0]) - wanted[$0]) <= 3 }
            }
            if matches { found.insert(name) }
        }
        return found
    }

    @Test(arguments: [ColorScheme.light, .dark])
    func aSetSymbolDrawsInItsRarityTint(scheme: ColorScheme) async throws {
        let table = try await CatalogSearch(catalog: try CatalogStore.bundled()).symbolTable()
        #expect(SetSymbol.imageName(setCode: "m10", table: table) != nil)
        for (rarity, name) in [("uncommon", "rarityUncommon"), ("rare", "rarityRare"), ("mythic", "rarityMythic")] {
            #expect(try Self.coloursDrawn(rarity: rarity, table: table, scheme: scheme) == [name], "\(rarity)")
        }
        for plain in ["common", nil] {
            #expect(try Self.coloursDrawn(rarity: plain, table: table, scheme: scheme) == ["setBadgeText"], "\(plain ?? "nil")")
        }
        // Without an image the badge shows the code, in its text colour whatever the rarity.
        #expect(try Self.coloursDrawn(rarity: "rare", table: .empty, scheme: scheme) == ["setBadgeText"], "the code")
    }

    /// The check itself fails for a name the bundle lacks and for an image with no visible pixel.
    @Test func aMissingOrClearImageFailsTheCheck() {
        #expect(!Self.draws("CardSymbols/NOT_A_SYMBOL"))
        let clear = UIGraphicsImageRenderer(size: CGSize(width: 8, height: 8)).image { _ in }
        #expect(!Self.hasVisiblePixel(clear))
    }
}
