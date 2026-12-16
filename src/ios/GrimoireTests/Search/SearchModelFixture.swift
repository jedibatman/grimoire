// A small catalog for the Search tab's models (change add-ios-catalog-and-collection, tasks
// 10.1, 10.2, and 10.4), written with CatalogStore.schemaSQL() and a manifest whose source date
// is 2026-11-27T10:06:22Z, and an AppModel over it with an in-memory user database and usage
// log. The cards are invented; none of their text is Scryfall's.
import Foundation
import GRDB
import GrimoireData
import GrimoireEvents
import Synchronization
import Testing

@testable import Grimoire

struct SearchModelFixture {
    static let sourceUpdatedAt = "2026-11-27T10:06:22Z"
    static let sourceDate = Timestamp.date(from: sourceUpdatedAt)!

    static let emberOracle = UUID(uuidString: "0d000000-0000-4000-8000-000000000001")!
    static let frostOracle = UUID(uuidString: "0d000000-0000-4000-8000-000000000002")!
    /// Ember Spark, TSB #7, released 2024-02-09: nonfoil and foil, USD 1234.565 and foil 2.00, with an image.
    static let emberNew = UUID(uuidString: "6d000000-0000-4000-8000-000000000001")!
    /// Ember Spark, TSA #146, released 2010-07-16: nonfoil, EUR 0.90 only.
    static let emberEUR = UUID(uuidString: "6d000000-0000-4000-8000-000000000002")!
    /// Ember Spark, TSA #147, released 2010-07-16: nonfoil, no price.
    static let emberNoPrice = UUID(uuidString: "6d000000-0000-4000-8000-000000000003")!
    /// Ember Spark, TSC #1, released 2025-03-01 in a memorabilia set: a special print, the
    /// newest, with no price.
    static let emberSpecial = UUID(uuidString: "6d000000-0000-4000-8000-000000000004")!
    /// Frost Shard, TSA #20, released 2010-07-16: nonfoil, USD 0.25.
    static let frost = UUID(uuidString: "6d000000-0000-4000-8000-000000000011")!
    static let emberPrints = [emberSpecial, emberNew, emberEUR, emberNoPrice]

    let folder: ScratchFolder
    let catalog: CatalogStore
    let user: UserDatabase
    let log: EventLog

    init() throws {
        folder = try ScratchFolder()
        let databaseURL = folder.url.appending(path: "catalog.sqlite")
        let manifestURL = folder.url.appending(path: "catalog-manifest.json")
        let queue = try DatabaseQueue(path: databaseURL.path)
        try queue.write { db in
            try db.execute(sql: try CatalogStore.schemaSQL())
            try Self.insertRows(db)
        }
        try queue.close()
        let manifest = """
            {
              "builder_version": 1,
              "catalog_bytes": 4096,
              "catalog_sha256": "\(String(repeating: "a", count: 64))",
              "counts": { "oracle_cards": 2, "prints": 5, "sets": 3, "symbols": 2 },
              "format": "grimoire-ios-catalog",
              "schema_sha256": "\(String(repeating: "b", count: 64))",
              "schema_version": 1,
              "seed": {
                "cards_sha256": "\(String(repeating: "c", count: 64))",
                "generated_at": "2026-12-04T17:54:50Z",
                "manifest_sha256": "\(String(repeating: "d", count: 64))",
                "sets_sha256": "\(String(repeating: "e", count: 64))",
                "source_updated_at": "\(Self.sourceUpdatedAt)",
                "symbology_sha256": "\(String(repeating: "f", count: 64))"
              },
              "sqlite_version": "3.53.0"
            }

            """
        try Data(manifest.utf8).write(to: manifestURL)
        catalog = try CatalogStore(databaseURL: databaseURL, manifestURL: manifestURL)
        user = try UserDatabase.inMemory()
        log = try Fixture.eventLog()
    }

    /// An AppModel over this catalog, user database, and log, through `Fixture.appModel`: no
    /// request reaches the network unless the test passes a transport and a network.
    /// `userDatabase: false` makes the user database fail to open.
    @MainActor
    func appModel(
        userDatabase: Bool = true, transport: any ScryfallTransport = StubTransport(.unexpected),
        network: any NetworkStatus = TestNetworkStatus(available: false)
    ) throws -> AppModel {
        let catalog = catalog, user = user, log = log
        return try Fixture.appModel(
            catalog: { catalog },
            userDatabase: { if userDatabase { return user } else { throw Fixture.Failure() } },
            eventLog: { log }, transport: transport, network: network)
    }

    /// The stored events named `name`, oldest first, as payloads.
    @MainActor
    func events(named name: String) async throws -> [[String: Any]] {
        try await Fixture.events(log).filter { $0.name == name }.map(Fixture.payload)
    }

    /// Writes a `present` overlay row for `printID` fetched at `fetchedAt`, keeping its catalog
    /// finishes (nonfoil) and with a USD price of 1.00.
    @MainActor
    func addPresentOverlay(_ printID: UUID, fetchedAt: String) async throws {
        try await user.writer.write { db in
            try db.execute(
                sql: """
                    INSERT OR REPLACE INTO catalog_print_overlay (print_id, status, fetched_at, has_nonfoil, has_foil,
                      has_etched, price_usd, price_usd_foil, price_usd_etched, price_eur, price_eur_foil, price_tix,
                      image_status, image_front, image_back)
                    VALUES (?, 'present', ?, 1, 0, 0, '1.00', NULL, NULL, NULL, NULL, NULL, 'missing', NULL, NULL)
                    """,
                arguments: [printID.uuidString.lowercased(), fetchedAt])
            try db.notifyChanges(in: Table("catalog_print_overlay"))
        }
    }

    /// Writes a `missing` overlay row for `printID`: Scryfall no longer lists it.
    @MainActor
    func addMissingOverlay(_ printID: UUID, fetchedAt: String) async throws {
        try await user.writer.write { db in
            try db.execute(
                sql: "INSERT OR REPLACE INTO catalog_print_overlay (print_id, status, fetched_at) VALUES (?, 'missing', ?)",
                arguments: [printID.uuidString.lowercased(), fetchedAt])
            try db.notifyChanges(in: Table("catalog_print_overlay"))
        }
    }

    private static func insertRows(_ db: Database) throws {
        try db.execute(sql: """
            INSERT INTO sets (code, name, set_type, released_at, parent_set_code, card_count, digital, icon_svg_uri) VALUES
              ('tsa', 'Invented Alpha Set', 'core', '2010-07-16', NULL, 300, 0, NULL),
              ('tsb', 'Invented Beta Set', 'expansion', '2024-02-09', NULL, 300, 0, NULL),
              ('tsc', 'Invented Memorabilia', 'memorabilia', '2025-03-01', NULL, 10, 0, NULL);
            INSERT INTO oracle_cards (key, id, name, layout, mana_cost, mana_value, type_line, oracle_text, power, toughness,
                loyalty, defense, colors, color_identity, keywords, legalities, reserved, print_count) VALUES
              (1, '\(emberOracle.uuidString.lowercased())', 'Ember Spark', 'normal', '{R}', 1.0, 'Instant',
               'Invented: deal 3 damage to any target.', NULL, NULL, NULL, NULL, 'R', 'R', '[]', 'LL', 0, 4),
              (2, '\(frostOracle.uuidString.lowercased())', 'Frost Shard', 'normal', '{U}', 1.0, 'Instant',
               'Invented: tap target creature.', NULL, NULL, NULL, NULL, 'U', 'U', '[]', 'LL', 0, 1);
            INSERT INTO oracle_search (rowid, name, type_line, oracle_text) VALUES
              (1, 'Ember Spark', 'Instant', 'Invented: deal 3 damage to any target.'),
              (2, 'Frost Shard', 'Instant', 'Invented: tap target creature.');
            INSERT INTO symbols (symbol, english, svg_uri, represents_mana, mana_value) VALUES
              ('{R}', 'one red mana', NULL, 1, 1.0),
              ('{U}', 'one blue mana', NULL, 1, 1.0);
            """)
        let insert = """
            INSERT INTO prints (id, oracle_key, name, set_code, collector_number, lang, released_at, rarity, layout,
              artist, has_nonfoil, has_foil, has_etched, promo, digital, full_art, frame, border_color,
              price_usd, price_usd_foil, price_usd_etched, price_eur, price_eur_foil, price_tix,
              image_status, image_front, image_back)
            VALUES (?, ?, ?, ?, ?, 'en', ?, ?, 'normal', 'An Invented Artist', 1, ?, 0, 0, 0, 0, '2015', 'black',
              ?, ?, NULL, ?, NULL, NULL, ?, ?, NULL)
            """
        let image = "https://cards.scryfall.io/normal/front/6/d/\(emberNew.uuidString.lowercased()).jpg?1700000000"
        // id, key, name, set, number, released, rarity, foil, USD, USD foil, EUR, image status, image.
        let rows: [[(any DatabaseValueConvertible)?]] = [
            [emberNew, 1, "Ember Spark", "tsb", "7", "2024-02-09", "rare", 1, "1234.565", "2.00", nil, "highres_scan", image],
            [emberEUR, 1, "Ember Spark", "tsa", "146", "2010-07-16", "common", 0, nil, nil, "0.90", "missing", nil],
            [emberSpecial, 1, "Ember Spark", "tsc", "1", "2025-03-01", "special", 0, nil, nil, nil, "missing", nil],
            [emberNoPrice, 1, "Ember Spark", "tsa", "147", "2010-07-16", "common", 0, nil, nil, nil, "missing", nil],
            [frost, 2, "Frost Shard", "tsa", "20", "2010-07-16", "common", 0, "0.25", nil, nil, "missing", nil],
        ]
        for row in rows {
            var values = row
            values[0] = (row[0] as? UUID)?.uuidString.lowercased()
            try db.execute(sql: insert, arguments: StatementArguments(values))
        }
        let info: [(String, String)] = [
            ("builder_version", "1"),
            ("legality_formats", "commander,modern"),
            ("oracle_count", "2"),
            ("print_count", "5"),
            ("schema_version", "1"),
            ("seed_generated_at", "2026-12-04T17:54:50Z"),
            ("seed_manifest_sha256", String(repeating: "d", count: 64)),
            ("seed_source_updated_at", sourceUpdatedAt),
            ("set_count", "3"),
            ("symbol_count", "2"),
        ]
        for (key, value) in info {
            try db.execute(sql: "INSERT INTO catalog_info (key, value) VALUES (?, ?)", arguments: [key, value])
        }
    }
}

/// A sleep the test ends by hand: each call waits until `resumeAll()`, or throws when its task
/// is cancelled first, as `Task.sleep` does.
final class ManualSleeper: Sendable {
    private struct State {
        var nextID = 0
        var waiting: [Int: (duration: Duration, continuation: CheckedContinuation<Void, any Error>)] = [:]
        var cancelled: Set<Int> = []
    }

    private let state = Mutex(State())

    /// The durations of the sleeps waiting now, in no particular order.
    var pending: [Duration] { state.withLock { $0.waiting.values.map(\.duration) } }

    var sleep: @Sendable (Duration) async throws -> Void {
        { [self] duration in try await wait(duration) }
    }

    private func wait(_ duration: Duration) async throws {
        let id = state.withLock { state -> Int in
            state.nextID += 1
            return state.nextID
        }
        try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, any Error>) in
                let cancelled = state.withLock { state -> Bool in
                    if state.cancelled.contains(id) { return true }
                    state.waiting[id] = (duration, continuation)
                    return false
                }
                if cancelled { continuation.resume(throwing: CancellationError()) }
            }
        } onCancel: {
            let continuation = state.withLock { state in
                state.cancelled.insert(id)
                return state.waiting.removeValue(forKey: id)?.continuation
            }
            continuation?.resume(throwing: CancellationError())
        }
    }

    /// Ends every sleep waiting now.
    func resumeAll() {
        let continuations = state.withLock { state in
            defer { state.waiting = [:] }
            return state.waiting.values.map(\.continuation)
        }
        for continuation in continuations { continuation.resume() }
    }
}
