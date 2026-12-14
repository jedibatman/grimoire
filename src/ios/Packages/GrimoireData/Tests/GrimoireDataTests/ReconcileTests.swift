// Reconcile with a new bundled catalog (design, Decision 8, print links): count the copies
// the catalog cannot resolve, change no copy, and record the catalog's hash. No code in
// GrimoireData ever rewrites a copy's catalog_print_id.
import Foundation
import GRDB
import Testing
@testable import GrimoireData

struct ReconcileTests {
    private static let firstHash = String(repeating: "1", count: 64)
    private static let secondHash = String(repeating: "2", count: 64)

    private static func recordedHash(_ database: UserDatabase) async throws -> String? {
        try await database.writer.read {
            try String.fetchOne($0, sql: "SELECT value FROM app_state WHERE key = 'catalog_sha256'")
        }
    }

    private static func copiesTable(_ database: UserDatabase) async throws -> [[DatabaseValue]] {
        try await database.writer.read { try tableValues($0, "copies") }
    }

    private static func insert(_ database: UserDatabase, _ copies: [Copy]) async throws {
        try await database.writer.write { db in for copy in copies { try copy.insert(db) } }
    }

    private static func copy(_ number: Int, print: UUID?) -> Copy {
        CopyFixture.copy(id: UUID(uuidString: "00000000-0000-4000-8000-00000000000\(number)")!, catalogPrintID: print)
    }

    @Test func aFirstInstallRecordsTheHash() async throws {
        let database = try UserDatabase.inMemory()
        let fixture = try CatalogFixture(catalogSHA256: Self.firstHash)
        defer { withExtendedLifetime(fixture) {} }
        let result = try await database.reconcile(with: fixture.open())
        #expect(result == CatalogReconcileResult(catalogChanged: true, firstInstall: true, unresolvedCopies: 0))
        #expect(try await Self.recordedHash(database) == Self.firstHash)
    }

    @Test func theSameHashChangesNothingAndReadsNoCopy() async throws {
        let database = try UserDatabase.inMemory()
        let fixture = try CatalogFixture(catalogSHA256: Self.firstHash)
        defer { withExtendedLifetime(fixture) {} }
        let catalog = try fixture.open()
        _ = try await database.reconcile(with: catalog)
        // A copy the catalog cannot resolve: had reconcile read the copies, it would count it.
        try await Self.insert(database, [Self.copy(1, print: UUID())])
        let before = try await Self.copiesTable(database)

        let result = try await database.reconcile(with: catalog)
        #expect(result == CatalogReconcileResult(catalogChanged: false, firstInstall: false, unresolvedCopies: 0))
        #expect(try await Self.recordedHash(database) == Self.firstHash)
        #expect(try await Self.copiesTable(database) == before)
    }

    @Test func aNewCatalogLackingACopysPrintCountsItAndChangesNoCopy() async throws {
        let database = try UserDatabase.inMemory()
        let first = try CatalogFixture(catalogSHA256: Self.firstHash)
        defer { withExtendedLifetime(first) {} }
        try await Self.insert(database, [
            Self.copy(1, print: CatalogFixture.emberSparkAlpha),
            Self.copy(2, print: CatalogFixture.tidalWispM10),
            Self.copy(3, print: nil),
        ])
        #expect(try await database.reconcile(with: first.open()).unresolvedCopies == 0)
        let before = try await Self.copiesTable(database)

        let second = try CatalogFixture(catalogSHA256: Self.secondHash, omitting: [CatalogFixture.emberSparkAlpha])

        defer { withExtendedLifetime(second) {} }
        let result = try await database.reconcile(with: second.open())
        #expect(result == CatalogReconcileResult(catalogChanged: true, firstInstall: false, unresolvedCopies: 1))
        #expect(try await Self.copiesTable(database) == before)
        let kept = try await database.writer.read { try Copy.fetchOne($0, key: Self.copy(1, print: nil).id) }
        #expect(kept?.catalogPrintID == CatalogFixture.emberSparkAlpha)
        #expect(try await Self.recordedHash(database) == Self.secondHash)
    }

    @Test func aPrintNewerThanTheCatalogIsCountedPerCopyAndKept() async throws {
        let database = try UserDatabase.inMemory()
        // As imported from a web backup made with a newer catalog: the id is kept as written.
        let newer = UUID(uuidString: "FEEDFACE-0000-4000-8000-0000000000AA")!
        try await Self.insert(database, [
            Self.copy(1, print: newer), Self.copy(2, print: newer), Self.copy(3, print: CatalogFixture.lumenVaultAlpha),
        ])
        let before = try await Self.copiesTable(database)

        let fixture = try CatalogFixture(catalogSHA256: Self.firstHash)

        defer { withExtendedLifetime(fixture) {} }
        let result = try await database.reconcile(with: fixture.open())
        #expect(result == CatalogReconcileResult(catalogChanged: true, firstInstall: true, unresolvedCopies: 2))
        #expect(try await Self.copiesTable(database) == before)
        let stored = try await database.writer.read {
            try String.fetchAll($0, sql: "SELECT catalog_print_id FROM copies WHERE id IN (?, ?)", arguments: [
                Self.copy(1, print: nil).id.uuidString.lowercased(), Self.copy(2, print: nil).id.uuidString.lowercased(),
            ])
        }
        #expect(stored == ["feedface-0000-4000-8000-0000000000aa", "feedface-0000-4000-8000-0000000000aa"])
    }
}

/// No `GrimoireData` source rewrites `catalog_print_id`: not by SQL, not through a GRDB
/// column assignment or conflict replacement, and not through a record update that writes
/// every column. The one assignment allowed is `Copy.init` storing its own argument.
struct PrintLinkSourceScanTests {
    private static var patterns: [(String, Regex<AnyRegexOutput>)] { [
        ("an SQL UPDATE that sets catalog_print_id", try! Regex(#"(?is)\bupdate\b[^;"]*?\bset\b[^;"]*?\bcatalog_print_id\b"#)),
        ("an SQL REPLACE of a copy", try! Regex(#"(?i)\breplace\s+into\s+copies\b"#)),
        ("a GRDB assignment to catalog_print_id", try! Regex(#"(?i)catalog_print_id"\s*\)\s*\.set\s*\("#)),
        ("a GRDB conflict replacement", try! Regex(#"onConflict:\s*\.replace\b"#)),
        ("an assignment to a copy's catalogPrintID", try! Regex(#"\.catalogPrintID\s*=(?!=)"#)),
        // A string literal is CodingKeys' raw value, never a UUID.
        ("an assignment to catalogPrintID", try! Regex(#"(?m)(?:^|[^.\w])catalogPrintID\s*=(?!=)(?!\s*")"#)),
        ("a record update", try! Regex(#"\.(?:update|updateAll|updateChanges|save|upsert|upsertAndFetch)\s*\("#)),
    ] }

    private static let initializerAssignment = "self.catalogPrintID = catalogPrintID"

    /// The text to scan: in `Copy.swift`, the body of `Copy`'s public initializer loses its
    /// one `self.catalogPrintID = catalogPrintID`; everywhere else the text is unchanged.
    static func scannable(_ text: String, fileName: String) -> String {
        guard fileName == "Copy.swift",
              let signature = text.range(of: "public init("),
              let open = text[signature.upperBound...].firstIndex(of: "{")
        else { return text }
        var depth = 0
        var index = open
        while index < text.endIndex {
            if text[index] == "{" { depth += 1 }
            if text[index] == "}" { depth -= 1; if depth == 0 { break } }
            index = text.index(after: index)
        }
        guard index < text.endIndex,
              let assignment = text.range(of: initializerAssignment, range: open..<index)
        else { return text }
        var scanned = text
        scanned.removeSubrange(assignment)
        return scanned
    }

    private static func violations(in text: String) -> [String] {
        patterns.filter { text.contains($0.1) }.map(\.0)
    }

    @Test(arguments: [
        "try db.execute(sql: \"UPDATE copies SET catalog_print_id = NULL WHERE id = ?\")",
        "try db.execute(sql: \"\"\"\n  update copies\n  set name = ?, catalog_print_id = ?\n  \"\"\")",
        "try Copy.updateAll(db, Column(\"catalog_print_id\").set(to: nil))",
        "copy.catalogPrintID = nil",
        "copy.catalogPrintID = other.catalogPrintID",
        "try copy.update(db)",
        "try copy.save(db)",
        "try db.execute(sql: \"INSERT OR REPLACE INTO copies (id, catalog_print_id) VALUES (?, NULL)\")",
        "try copy.insert(db, onConflict: .replace)",
        "mutating func unlink() { catalogPrintID = nil }",
        "self.catalogPrintID = catalogPrintID",
    ])
    func thePatternsCatchARewrite(_ sample: String) {
        #expect(!Self.violations(in: sample).isEmpty)
    }

    @Test(arguments: [
        "INSERT INTO app_state (key, value) VALUES (?, ?) ON CONFLICT (key) DO UPDATE SET value = excluded.value",
        "INSERT OR REPLACE INTO app_state (key, value) VALUES ('catalog_sha256', ?)",
        "SELECT catalog_print_id FROM copies WHERE catalog_print_id IS NOT NULL",
        "#expect(kept?.catalogPrintID == expected)",
        "case id, catalogPrintID = \"catalogPrintId\", finish",
    ])
    func thePatternsLeaveReadsAlone(_ sample: String) {
        #expect(Self.violations(in: sample).isEmpty)
    }

    @Test func onlyCopysInitializerMayStoreItsArgument() throws {
        let text = try String(contentsOf: Self.sources.appending(path: "Copy.swift"), encoding: .utf8)
        #expect(Self.violations(in: Self.scannable(text, fileName: "Copy.swift")).isEmpty)
        let outside = text + "\nextension Copy {\n    mutating func relink(_ catalogPrintID: UUID?) {\n        "
            + Self.initializerAssignment + "\n    }\n}\n"
        #expect(!Self.violations(in: Self.scannable(outside, fileName: "Copy.swift")).isEmpty)
        #expect(!Self.violations(in: Self.scannable(text, fileName: "Other.swift")).isEmpty)
    }

    private static var sources: URL {
        URL(filePath: #filePath)
            .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
            .appending(path: "Sources/GrimoireData", directoryHint: .isDirectory)
    }

    @Test func noGrimoireDataSourceRewritesAPrintLink() throws {
        let enumerator = try #require(FileManager.default.enumerator(at: Self.sources, includingPropertiesForKeys: nil))
        var scanned: [String] = []
        for case let url as URL in enumerator where ["swift", "sql"].contains(url.pathExtension) {
            let text = Self.scannable(try String(contentsOf: url, encoding: .utf8), fileName: url.lastPathComponent)
            scanned.append(url.lastPathComponent)
            #expect(Self.violations(in: text).isEmpty, "\(url.lastPathComponent): \(Self.violations(in: text))")
        }
        // The scan must have read the store sources, or it proves nothing.
        #expect(Set(scanned).isSuperset(of: [
            "UserDatabase.swift", "CatalogStore.swift", "Copy.swift", "Migration0001Copies.swift", "UserDatabaseMigrations.swift",
        ]))
    }
}
