// swift-tools-version: 6.0

import PackageDescription

let package = Package(
    name: "EtaBarMacOS",
    platforms: [
        .macOS(.v14),
    ],
    products: [
        .library(
            name: "EtaBarCore",
            targets: ["EtaBarCore"]
        ),
        .library(
            name: "EtaBarUI",
            targets: ["EtaBarUI"]
        ),
        .executable(
            name: "EtaBarApp",
            targets: ["EtaBarApp"]
        ),
    ],
    targets: [
        .target(
            name: "EtaBarCore",
            path: "Sources/EtaBarCore"
        ),
        .target(
            name: "EtaBarUI",
            dependencies: ["EtaBarCore"],
            path: "Sources/EtaBarUI"
        ),
        .executableTarget(
            name: "EtaBarApp",
            dependencies: ["EtaBarCore", "EtaBarUI"],
            path: "Sources/EtaBarApp"
        ),
        .testTarget(
            name: "EtaBarTests",
            dependencies: ["EtaBarCore", "EtaBarUI"],
            path: "Tests/EtaBarTests"
        ),
    ],
    swiftLanguageModes: [.v6]
)
