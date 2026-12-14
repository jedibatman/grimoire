// The "Bundle Catalog" build phase copies both catalog files into the app (design,
// Decision 7). These tests run inside the built app, so Bundle.main is its bundle.
import Foundation
import Testing

@Test(arguments: ["catalog.sqlite", "catalog-manifest.json"])
func appBundleHoldsCatalogFile(_ name: String) throws {
    let url = try #require(Bundle.main.resourceURL).appending(path: name)
    let size = try url.resourceValues(forKeys: [.fileSizeKey]).fileSize
    #expect((size ?? 0) > 0)
}
