// A placeholder test; the GrimoireData task replaces it with the store tests.
import Testing
@testable import GrimoireData

@Test func catalogSchemaIsBundled() {
    #expect(GrimoireDataResources.catalogSchemaURL != nil)
}
