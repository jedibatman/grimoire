// The `updated_at` invariant's guard (task 7.3; design, Decision 13): every source under
// `Sources/GrimoireCollection/` is read, and an `UPDATE copies` statement or a GRDB record
// update (`update(db`, `save(db`, `updateAll(`, `updateChanges(`, `upsert(db`) anywhere but
// inside `Timestamps.rewriteCopies` fails the test. Comments count too, so the guard cannot be
// dodged by where the text sits.
import Foundation
import Testing

@Suite struct UpdatedAtInvariantTests {
    static let helperFile = "Timestamps.swift"
    static let helperDeclaration = "static func rewriteCopies("

    /// Simple word boundaries: Unicode's would join `copy.update` into one word and miss it.
    static var patterns: [Regex<Substring>] {
        [
            try! Regex(#"(?i)\bUPDATE\s+copies\b"#),
            try! Regex(#"\bupdate\(\s*db\b"#),
            try! Regex(#"\bsave\(\s*db\b"#),
            try! Regex(#"\bupdateAll\("#),
            try! Regex(#"\bupdateChanges\("#),
            try! Regex(#"\bupsert\(\s*db\b"#),
        ].map { $0.wordBoundaryKind(.simple) }
    }

    /// Each match outside the helper's body, as `file: text`. A helper file without the helper is one violation.
    static func violations(in sources: [String: String]) -> [String] {
        var found: [String] = []
        for (file, text) in sources.sorted(by: { $0.key < $1.key }) {
            var allowed: Range<String.Index>?
            if file == helperFile {
                allowed = helperBody(in: text)
                if allowed == nil { found.append("\(file): no \(helperDeclaration)") }
            }
            for pattern in patterns {
                for match in text.matches(of: pattern) where !(allowed?.contains(match.range.lowerBound) ?? false) {
                    found.append("\(file): \(match.output)")
                }
            }
        }
        return found
    }

    /// The range from the helper's opening brace to its matching closing brace.
    static func helperBody(in text: String) -> Range<String.Index>? {
        guard let declaration = text.range(of: helperDeclaration),
              let open = text[declaration.upperBound...].firstIndex(of: "{")
        else { return nil }
        var depth = 0
        var index = open
        while index < text.endIndex {
            switch text[index] {
            case "{": depth += 1
            case "}":
                depth -= 1
                if depth == 0 { return open..<text.index(after: index) }
            default: break
            }
            index = text.index(after: index)
        }
        return nil
    }

    /// Every Swift source of the GrimoireCollection target, by file name.
    static func packageSources() throws -> [String: String] {
        let folder = URL(filePath: #filePath)
            .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
            .appending(path: "Sources/GrimoireCollection", directoryHint: .isDirectory)
        let files = try FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil)
            .filter { $0.pathExtension == "swift" }
        return try Dictionary(uniqueKeysWithValues: files.map {
            ($0.lastPathComponent, try String(contentsOf: $0, encoding: .utf8))
        })
    }

    @Test func copiesAreUpdatedOnlyThroughTheTimestampsHelper() throws {
        let sources = try Self.packageSources()
        #expect(sources.keys.contains(Self.helperFile))
        #expect(sources.count >= 8)
        #expect(Self.violations(in: sources) == [])
        let helper = try #require(sources[Self.helperFile])
        #expect(helper.matches(of: Self.patterns[0]).count == 1)
    }

    @Test func theGuardFindsEachForbiddenForm() {
        let helper = """
            enum Timestamps {
                static func rewriteCopies(_ db: Database) throws {
                    if true { try db.execute(sql: "UPDATE copies SET name = ?") }
                }
                static func other(_ db: Database) throws {
                    try db.execute(sql: "UPDATE copies SET notes = NULL")
                }
            }
            """
        let elsewhere = """
            try db.execute(sql: \"""
                update
                  copies SET finish = 'foil'
                \""")
            try copy.update(db)
            try copy.save(db)
            try Copy.filter(key: id).updateAll(db, Column("notes").set(to: nil))
            try copy.updateChanges(db, from: old)
            try copy.upsert(db)
            try db.execute(sql: "UPDATE app_state SET value = ?")
            """
        #expect(Self.violations(in: ["Timestamps.swift": helper, "Edits.swift": elsewhere]) == [
            "Edits.swift: update\n      copies", "Edits.swift: update(db", "Edits.swift: save(db", "Edits.swift: updateAll(",
            "Edits.swift: updateChanges(", "Edits.swift: upsert(db", "Timestamps.swift: UPDATE copies",
        ])
        #expect(Self.violations(in: ["Timestamps.swift": "enum Timestamps {}"]) == ["Timestamps.swift: no \(Self.helperDeclaration)"])
    }
}
