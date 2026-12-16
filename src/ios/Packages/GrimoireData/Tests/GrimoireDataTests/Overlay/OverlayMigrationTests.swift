// Migrations 0010 to 0012 (design, Decision 20 and Global Constraints): they create only
// this change's three tables, whose CHECKs refuse a bad row from any writer, and they
// leave change 1's copies and app_state tables and their rows exactly as they were.
import Foundation
import GRDB
import Testing
@testable import GrimoireData

struct OverlayMigrationTests {
    private static let printID = "1a1b2c3d-0000-4000-8000-000000000001"

    private static let presentOverlay: [String: DatabaseValue] = [
        "print_id": printID.databaseValue,
        "status": "present".databaseValue,
        "fetched_at": "2026-12-15T09:00:00Z".databaseValue,
        "has_nonfoil": 1.databaseValue,
        "has_foil": 0.databaseValue,
        "has_etched": 0.databaseValue,
        "price_usd": "1.40".databaseValue,
        "image_status": "highres_scan".databaseValue,
        "image_front": "https://cards.scryfall.io/normal/front/1/a/1a1b2c3d-0000-4000-8000-000000000001.jpg".databaseValue,
    ]

    private static let missingOverlay: [String: DatabaseValue] = [
        "print_id": printID.databaseValue,
        "status": "missing".databaseValue,
        "fetched_at": "2026-12-15T09:00:00Z".databaseValue,
    ]

    private static let finishedRun: [String: DatabaseValue] = [
        "trigger": "schedule".databaseValue,
        "started_at": "2026-12-15T09:00:00Z".databaseValue,
        "finished_at": "2026-12-15T09:00:05Z".databaseValue,
        "outcome": "completed".databaseValue,
        "requested": 75.databaseValue,
        "updated": 74.databaseValue,
        "not_found": 1.databaseValue,
    ]

    private static let recentView: [String: DatabaseValue] = [
        "oracle_id": "0a1b2c3d-0000-4000-8000-000000000001".databaseValue,
        "viewed_at": "2026-12-15T09:00:00Z".databaseValue,
    ]

    private static func insert(_ table: String, _ row: [String: DatabaseValue], into database: UserDatabase) throws {
        let columns = row.keys.sorted()
        try database.writer.write { db in
            try db.execute(
                sql: "INSERT INTO \(table) (\(columns.joined(separator: ", "))) VALUES (\(columns.map { _ in "?" }.joined(separator: ", ")))",
                arguments: StatementArguments(columns.map { row[$0]! }))
        }
    }

    private static func insert(_ table: String, _ row: [String: DatabaseValue]) throws {
        try insert(table, row, into: UserDatabase.inMemory())
    }

    /// Expects the insert to fail on a CHECK constraint, not on a missing table or column.
    private static func expectCheckRefuses(
        _ table: String, _ row: [String: DatabaseValue], sourceLocation: SourceLocation = #_sourceLocation
    ) {
        let error = #expect(throws: DatabaseError.self, sourceLocation: sourceLocation) { try insert(table, row) }
        #expect(error?.extendedResultCode == .SQLITE_CONSTRAINT_CHECK, "\(String(describing: error))", sourceLocation: sourceLocation)
    }

    @Test func theMigrationListHoldsThisChangesThreeInOrder() {
        let identifiers = UserDatabaseMigrations.all.map(\.identifier)
        #expect(Array(identifiers.filter { $0.hasPrefix("001") }) == [
            "0010_catalog_print_overlay", "0011_catalog_refresh_runs", "0012_recent_card_views",
        ])
    }

    @Test func eachTableExistsAfterMigratingAnInMemoryDatabase() async throws {
        let database = try UserDatabase.inMemory()
        let objects = try await database.writer.read { db in
            try Row.fetchAll(db, sql: """
                SELECT type, name FROM sqlite_master
                WHERE name IN ('catalog_print_overlay', 'catalog_refresh_runs', 'recent_card_views',
                               'catalog_print_overlay_fetched_at', 'recent_card_views_viewed_at')
                ORDER BY name
                """).map { "\($0["type"] as String) \($0["name"] as String)" }
        }
        #expect(objects == [
            "table catalog_print_overlay",
            "index catalog_print_overlay_fetched_at",
            "table catalog_refresh_runs",
            "table recent_card_views",
            "index recent_card_views_viewed_at",
        ])
    }

    @Test func validRowsAreAccepted() throws {
        try Self.insert("catalog_print_overlay", Self.presentOverlay)
        try Self.insert("catalog_print_overlay", Self.missingOverlay)
        try Self.insert("catalog_refresh_runs", Self.finishedRun)
        try Self.insert("catalog_refresh_runs", [
            "trigger": "view".databaseValue, "started_at": "2026-12-15T09:00:00Z".databaseValue,
        ])
        try Self.insert("recent_card_views", Self.recentView)
    }

    @Test func anOverlayCheckRefusesAnUpperCasePrintID() {
        Self.expectCheckRefuses("catalog_print_overlay", Self.presentOverlay.merging(["print_id": Self.printID.uppercased().databaseValue]) { $1 })
    }

    @Test func anOverlayCheckRefusesStatusGone() {
        Self.expectCheckRefuses("catalog_print_overlay", Self.presentOverlay.merging(["status": "gone".databaseValue]) { $1 })
    }

    @Test(arguments: ["has_nonfoil", "has_foil", "has_etched"])
    func aPresentOverlayRefusesANullFinishFlag(_ column: String) {
        Self.expectCheckRefuses("catalog_print_overlay", Self.presentOverlay.merging([column: .null]) { $1 })
    }

    @Test(arguments: [
        "has_nonfoil", "price_usd", "price_usd_foil", "price_usd_etched", "price_eur", "price_eur_foil", "price_tix",
        "image_status", "image_front", "image_back",
    ])
    func aMissingOverlayRefusesAValue(_ column: String) {
        let value: DatabaseValue = column == "has_nonfoil" ? 1.databaseValue : "0.25".databaseValue
        Self.expectCheckRefuses("catalog_print_overlay", Self.missingOverlay.merging([column: value]) { $1 })
    }

    @Test(arguments: ["2026-12-15T09:00:00.120Z", "2026-12-15 09:00:00", "2026-12-15T09:00:00"])
    func anOverlayCheckRefusesAFetchedAtThatIsNotWholeSecondsUTC(_ text: String) {
        Self.expectCheckRefuses("catalog_print_overlay", Self.presentOverlay.merging(["fetched_at": text.databaseValue]) { $1 })
    }

    @Test func aRunCheckRefusesAnOutcomeWithoutFinishedAt() {
        Self.expectCheckRefuses("catalog_refresh_runs", Self.finishedRun.merging(["finished_at": .null]) { $1 })
        Self.expectCheckRefuses("catalog_refresh_runs", Self.finishedRun.merging(["outcome": .null]) { $1 })
    }

    @Test func aRunCheckRefusesTriggerAuto() {
        Self.expectCheckRefuses("catalog_refresh_runs", Self.finishedRun.merging(["trigger": "auto".databaseValue]) { $1 })
    }

    @Test func aRecentViewCheckRefusesAnUpperCaseOracleID() {
        Self.expectCheckRefuses(
                "recent_card_views",
                Self.recentView.merging(["oracle_id": "0A1B2C3D-0000-4000-8000-000000000001".databaseValue]) { $1 })
    }

    /// Every schema object of change 1's two tables: type, name, and CREATE text.
    private static func changeOneSchema(_ db: Database) throws -> [String] {
        try Row.fetchAll(db, sql: """
            SELECT type, name, sql FROM sqlite_master
            WHERE tbl_name IN ('copies', 'app_state') ORDER BY type, name
            """).map { row in [row["type"], row["name"], row["sql"] ?? ""].joined(separator: "\u{1F}") }
    }

    @Test func migratingAStoreWithACopyLeavesTheCopyAndChangeOnesSchemaUnchanged() async throws {
        let folder = try TemporaryFolder()
        let url = folder.url.appending(path: "user.sqlite")
        let changeOne = Array(UserDatabaseMigrations.all.prefix(2))
        try #require(changeOne.map(\.identifier) == ["0001_copies", "0002_app_state"])

        let before: (copies: [[DatabaseValue]], appState: [[DatabaseValue]], schema: [String])
        do {
            let database = try UserDatabase(url: url, migrations: changeOne)
            try await database.writer.write { db in
                try CopyFixture.copy(catalogPrintID: UUID(uuidString: Self.printID), notes: "binder 2").insert(db)
                try db.execute(sql: "INSERT INTO app_state (key, value) VALUES ('catalog_sha256', 'abc')")
            }
            before = try await database.writer.read { db in
                (copies: try tableValues(db, "copies"), appState: try Row.fetchAll(db, sql: "SELECT key, value FROM app_state ORDER BY key").map { Array($0.databaseValues) }, schema: try Self.changeOneSchema(db))
            }
            try database.writer.close()
        }

        let database = try UserDatabase(url: url)
        let after = try await database.writer.read { db in
            (copies: try tableValues(db, "copies"), appState: try Row.fetchAll(db, sql: "SELECT key, value FROM app_state ORDER BY key").map { Array($0.databaseValues) }, schema: try Self.changeOneSchema(db))
        }
        #expect(before.copies.count == 1)
        #expect(after.copies == before.copies)
        #expect(after.appState == before.appState)
        #expect(after.schema == before.schema)
        let applied = try await database.writer.read {
            try String.fetchAll($0, sql: "SELECT identifier FROM grdb_migrations ORDER BY identifier")
        }
        #expect(applied.filter { $0.hasPrefix("001") } == ["0010_catalog_print_overlay", "0011_catalog_refresh_runs", "0012_recent_card_views"])
        try database.writer.close()
    }
}
