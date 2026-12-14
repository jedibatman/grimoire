// swift-tools-version: 6.2
import PackageDescription

let package = Package(
    name: "GrimoireEvents",
    platforms: [.iOS("27.0"), .macOS("27.0")],
    products: [.library(name: "GrimoireEvents", targets: ["GrimoireEvents"])],
    dependencies: [
        .package(url: "https://github.com/groue/GRDB.swift", exact: "7.12.1"),
    ],
    targets: [
        .target(
            name: "GrimoireEvents",
            dependencies: [
                .product(name: "GRDB", package: "GRDB.swift"),
            ]
        ),
        .testTarget(
            name: "GrimoireEventsTests",
            dependencies: [
                "GrimoireEvents",
                .product(name: "GRDB", package: "GRDB.swift"),
            ],
            resources: [.copy("Fixtures/usage-events-export.jsonl")]
        ),
    ],
    swiftLanguageModes: [.v6]
)
