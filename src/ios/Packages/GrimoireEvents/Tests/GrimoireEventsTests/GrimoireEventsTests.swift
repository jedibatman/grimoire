// A placeholder test; the GrimoireEvents task replaces it with the usage log tests.
import Testing
@testable import GrimoireEvents

@Test func storageOpensSQLite() throws {
    #expect(try !GrimoireEventsStorage.sqliteVersion().isEmpty)
}
