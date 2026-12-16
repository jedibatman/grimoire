// The `updated_at` invariant's guard (task 7.3; design, Decision 13): every source under
// `Sources/GrimoireCollection/`, subfolders included, is read, and a statement that updates or
// replaces `copies` rows (`UPDATE`, `UPDATE OR …`, `REPLACE INTO`, `INSERT OR REPLACE INTO`, an
// upsert's `DO UPDATE`) or a GRDB record update (`update(`, `save(`, `upsert(`, `updateChanges(`,
// their `AndFetch` forms, `updateAll(`, `onConflict: .replace`) anywhere but inside
// `Timestamps.rewriteCopies` fails the test. Comments count too, so the guard cannot be dodged
// by where the text sits.
import Foundation
import Testing

@Suite struct UpdatedAtInvariantTests {
    static let helperFile = "Timestamps.swift"
    static let helperDeclaration = "static func rewriteCopies("

    /// Simple word boundaries: Unicode's would join `copy.update` into one word and miss it.
    static var patterns: [Regex<Substring>] {
        [
            try! Regex(#"(?i)\b(?:UPDATE(?:\s+OR\s+\w+)?|REPLACE\s+INTO|INSERT\s+OR\s+REPLACE\s+INTO)\s+["`\[]?(?:main\.)?copies\b"#),
            try! Regex(#"(?i)\bON\s+CONFLICT\b[^;]*?\bDO\s+UPDATE\b"#),
            try! Regex(#"\b(?:update|upsert|save|updateChanges)(?:AndFetch)?\("#),
            try! Regex(#"\bupdateAll\("#),
            try! Regex(#"onConflict:\s*\.replace\b"#),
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

    /// Every Swift source of the GrimoireCollection target, by path under its folder.
    static func packageSources() throws -> [String: String] {
        try swiftSources(under: URL(filePath: #filePath)
            .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
            .appending(path: "Sources/GrimoireCollection", directoryHint: .isDirectory))
    }

    /// Every `.swift` file under `folder`, subfolders included, by its path relative to `folder`.
    static func swiftSources(under folder: URL) throws -> [String: String] {
        let base = folder.standardizedFileURL.path(percentEncoded: false)
        let prefix = base.hasSuffix("/") ? base : base + "/"
        guard let files = FileManager.default.enumerator(at: folder, includingPropertiesForKeys: nil) else { return [:] }
        var sources: [String: String] = [:]
        for case let file as URL in files where file.pathExtension == "swift" {
            let path = file.standardizedFileURL.path(percentEncoded: false)
            sources[path.hasPrefix(prefix) ? String(path.dropFirst(prefix.count)) : path] =
                try String(contentsOf: file, encoding: .utf8)
        }
        return sources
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
            try db.execute(sql: "UPDATE OR IGNORE copies SET notes = NULL")
            try db.execute(sql: "UPDATE "copies" SET notes = NULL")
            try db.execute(sql: "UPDATE main.copies SET notes = NULL")
            try db.execute(sql: "INSERT OR REPLACE INTO copies (id) VALUES (?)")
            try db.execute(sql: "REPLACE INTO copies (id) VALUES (?)")
            try db.execute(sql: "INSERT INTO copies (id) VALUES (?) ON CONFLICT (id) DO UPDATE SET notes = NULL")
            try copy.update(db)
            try copy.save(db)
            try copy.updateChanges(db, from: old)
            try copy.upsert(db)
            _ = try copy.updateAndFetch(db)
            _ = try copy.upsertAndFetch(db)
            _ = try copy.saveAndFetch(db)
            _ = try copy.updateChangesAndFetch(db, modify: { $0.notes = nil })
            try Copy.filter(key: id).updateAll(db, Column("notes").set(to: nil))
            try copy.insert(db, onConflict: .replace)
            try db.execute(sql: "UPDATE app_state SET value = ?")
            try db.execute(sql: "INSERT INTO copies (id) VALUES (?)")
            """
        #expect(Self.violations(in: ["Timestamps.swift": helper, "Sub/Edits.swift": elsewhere]) == [
            "Sub/Edits.swift: update\n      copies", "Sub/Edits.swift: UPDATE OR IGNORE copies",
            "Sub/Edits.swift: UPDATE \"copies", "Sub/Edits.swift: UPDATE main.copies",
            "Sub/Edits.swift: INSERT OR REPLACE INTO copies", "Sub/Edits.swift: REPLACE INTO copies",
            "Sub/Edits.swift: ON CONFLICT (id) DO UPDATE",
            "Sub/Edits.swift: update(", "Sub/Edits.swift: save(", "Sub/Edits.swift: updateChanges(",
            "Sub/Edits.swift: upsert(", "Sub/Edits.swift: updateAndFetch(", "Sub/Edits.swift: upsertAndFetch(",
            "Sub/Edits.swift: saveAndFetch(", "Sub/Edits.swift: updateChangesAndFetch(",
            "Sub/Edits.swift: updateAll(", "Sub/Edits.swift: onConflict: .replace",
            "Timestamps.swift: UPDATE copies",
        ])
        #expect(Self.violations(in: ["Timestamps.swift": "enum Timestamps {}"]) == ["Timestamps.swift: no \(Self.helperDeclaration)"])
    }

    @Test func sourcesInSubfoldersAreRead() throws {
        let folder = try TemporaryFolder()
        let sub = folder.url.appending(path: "Sub", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: sub, withIntermediateDirectories: true)
        try Data("top".utf8).write(to: folder.url.appending(path: "Top.swift"))
        try Data("nested".utf8).write(to: sub.appending(path: "Nested.swift"))
        try Data("notes".utf8).write(to: sub.appending(path: "Notes.md"))
        #expect(try Self.swiftSources(under: folder.url) == ["Top.swift": "top", "Sub/Nested.swift": "nested"])
    }
}
