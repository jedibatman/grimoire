// swift-tools-version: 6.2
import PackageDescription

let package = Package(
    name: "GrimoireCollection",
    platforms: [.iOS("27.0"), .macOS("27.0")],
    products: [.library(name: "GrimoireCollection", targets: ["GrimoireCollection"])],
    dependencies: [
        .package(path: "../GrimoireData"),
        .package(url: "https://github.com/groue/GRDB.swift", exact: "7.12.1"),
    ],
    targets: [
        .target(
            name: "GrimoireCollection",
            dependencies: [
                .product(name: "GrimoireData", package: "GrimoireData"),
                .product(name: "GRDB", package: "GRDB.swift"),
            ]
        ),
        .testTarget(name: "GrimoireCollectionTests", dependencies: ["GrimoireCollection"]),
    ],
    swiftLanguageModes: [.v6]
)
