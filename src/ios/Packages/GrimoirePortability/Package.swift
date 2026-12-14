// swift-tools-version: 6.2
import PackageDescription

let package = Package(
    name: "GrimoirePortability",
    platforms: [.iOS("27.0"), .macOS("27.0")],
    products: [.library(name: "GrimoirePortability", targets: ["GrimoirePortability"])],
    dependencies: [
        .package(path: "../GrimoireData"),
        .package(path: "../GrimoireCollection"),
        .package(url: "https://github.com/groue/GRDB.swift", exact: "7.12.1"),
    ],
    targets: [
        .target(
            name: "GrimoirePortability",
            dependencies: [
                .product(name: "GrimoireData", package: "GrimoireData"),
                .product(name: "GrimoireCollection", package: "GrimoireCollection"),
                .product(name: "GRDB", package: "GRDB.swift"),
            ]
        ),
        .testTarget(name: "GrimoirePortabilityTests", dependencies: ["GrimoirePortability"]),
    ],
    swiftLanguageModes: [.v6]
)
