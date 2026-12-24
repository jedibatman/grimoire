// The filled button's text is readable in light and dark (change readable-ios-filled-buttons,
// Decision 2). Each test draws a button in a window and measures the drawn pixels, so a system
// style that ignored our text colour would fail.
import SwiftUI
import Testing
import UIKit

@testable import Grimoire

@MainActor
struct FilledButtonStyleTests {
    /// The drawn button's fill, its most common colour, and the best contrast of any pixel of
    /// its label against that fill.
    private struct Drawn {
        let fill: [UInt8]
        let contrast: Double
    }

    /// Draws `button` in a window of the given appearance. The label is a row of full blocks, so
    /// its pixels hold the text colour itself and not only the blend at a thin letter's edge.
    private func draw(_ button: some View, _ style: UIUserInterfaceStyle) async throws -> Drawn {
        let scene = try #require(UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }.first)
        let window = UIWindow(windowScene: scene)
        window.frame = CGRect(x: 0, y: 0, width: 300, height: 200)
        window.overrideUserInterfaceStyle = style
        let host = UIHostingController(rootView: button)
        // The scene's safe area would push the button down, out of the middle.
        host.safeAreaRegions = []
        window.rootViewController = host
        window.isHidden = false
        defer { window.isHidden = true }
        try await Task.sleep(for: .milliseconds(500))

        let format = UIGraphicsImageRendererFormat()
        format.scale = 1
        format.opaque = true
        format.preferredRange = .standard
        let image = UIGraphicsImageRenderer(bounds: window.bounds, format: format).image { _ in
            window.drawHierarchy(in: window.bounds, afterScreenUpdates: true)
        }
        // The middle of the button: its label and the fill around it, and none of its edge.
        let middle = try #require(image.cgImage?.cropping(to: CGRect(x: 100, y: 88, width: 100, height: 24)))
        let pixels = try SymbolImagesTests.pixels(of: middle)
        let colors = stride(from: 0, to: pixels.count, by: 4).map { Array(pixels[$0..<$0 + 3]) }
        let fill = try #require(Dictionary(grouping: colors, by: { $0 }).max { $0.value.count < $1.value.count }?.key)
        return Drawn(fill: fill, contrast: colors.map { contrast($0, fill) }.max() ?? 1)
    }

    private func contrast(_ first: [UInt8], _ second: [UInt8]) -> Double {
        func luminance(_ color: [UInt8]) -> Double {
            SymbolImagesTests.luminance(
                red: Double(color[0]) / 255, green: Double(color[1]) / 255, blue: Double(color[2]) / 255)
        }
        return SymbolImagesTests.contrast(luminance(first), luminance(second))
    }

    private var label: some View { Text("██").frame(width: 200, height: 60) }

    @Test(arguments: [UIUserInterfaceStyle.light, .dark])
    func enabledTextIsReadable(_ style: UIUserInterfaceStyle) async throws {
        let drawn = try await draw(Button {} label: { label }.buttonStyle(.filled), style)
        #expect(drawn.contrast >= 4.5, "\(drawn)")
    }

    @Test(arguments: [UIUserInterfaceStyle.light, .dark])
    func pressedTextIsReadable(_ style: UIUserInterfaceStyle) async throws {
        let enabled = try await draw(FilledButtonLabel(label: label, isPressed: false), style)
        let pressed = try await draw(FilledButtonLabel(label: label, isPressed: true), style)
        #expect(pressed.contrast >= 4.5, "\(pressed)")
        #expect(pressed.fill != enabled.fill, "A press shows no change")
    }

    @Test(arguments: [UIUserInterfaceStyle.light, .dark])
    func disabledTextIsReadable(_ style: UIUserInterfaceStyle) async throws {
        let drawn = try await draw(Button {} label: { label }.buttonStyle(.filled).disabled(true), style)
        #expect(drawn.contrast >= 4.5, "\(drawn)")
    }

    /// If this fails, the system's prominent button has become readable on the dark palette's
    /// gold, or the drawing above no longer catches a button that is not.
    @Test func theSystemsOwnTextIsNotReadableInDark() async throws {
        let system = Button {} label: { label }.buttonStyle(.borderedProminent).tint(Color.grimoire.accent)
        let drawn = try await draw(system, .dark)
        #expect(drawn.contrast > 1.5 && drawn.contrast < 4.5, "\(drawn)")
    }
}
