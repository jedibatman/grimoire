// swift-tools-version: 6.2
import PackageDescription

let package = Package(
    name: "GrimoireRecognition",
    platforms: [.iOS("27.0"), .macOS("27.0")],
    products: [.library(name: "GrimoireRecognition", targets: ["GrimoireRecognition"])],
    dependencies: [],
    targets: [
        .target(
            name: "GrimoireRecognition",
            dependencies: []
        ),
        .testTarget(name: "GrimoireRecognitionTests", dependencies: ["GrimoireRecognition"]),
    ],
    swiftLanguageModes: [.v6]
)
