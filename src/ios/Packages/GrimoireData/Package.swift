// swift-tools-version: 6.2
import PackageDescription

let package = Package(
    name: "GrimoireData",
    platforms: [.iOS("27.0"), .macOS("27.0")],
    products: [.library(name: "GrimoireData", targets: ["GrimoireData"])],
    dependencies: [
        .package(url: "https://github.com/groue/GRDB.swift", exact: "7.12.1"),
    ],
    targets: [
        .target(
            name: "GrimoireData",
            dependencies: [
                .product(name: "GRDB", package: "GRDB.swift"),
            ],
            resources: [.copy("Resources/catalog-schema.sql")]
        ),
        .testTarget(
            name: "GrimoireDataTests",
            dependencies: [
                "GrimoireData",
                .product(name: "GRDB", package: "GRDB.swift"),
            ]
        ),
    ],
    swiftLanguageModes: [.v6]
)
