// A catalog search text made safe to query (change add-ios-catalog-and-collection,
// Decision 3): trimmed and cut to 200 code points, split into words for an FTS5 prefix
// match on the name column, and escaped for a LIKE substring match. Nothing the reader
// types is ever FTS5 or LIKE syntax.
import Foundation

struct SearchQuery: Sendable, Equatable {
    static let maximumCodePoints = 200
    static let minimumCodePoints = 2
    static let substringMinimumCodePoints = 3

    /// The text, trimmed and cut to `maximumCodePoints` code points.
    let text: String
    /// The runs of letters and digits in `text`, as FTS5's `unicode61` tokenizer splits it.
    let words: [String]

    /// False when the raw text held a U+0000, which no stored name can hold, so the search
    /// matches nothing (the web's `CatalogSearchProductRule.IsStorable`). SQLite's LIKE stops
    /// at a NUL, so it would otherwise match every name.
    let isStorable: Bool

    init(_ raw: String) {
        isStorable = !raw.unicodeScalars.contains("\u{0}")
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        text = String(String.UnicodeScalarView(trimmed.unicodeScalars.prefix(Self.maximumCodePoints)))
        words = text
            .split { !($0.isLetter || $0.isNumber) }
            .map(String.init)
    }

    var codePoints: Int { text.unicodeScalars.count }
    var isEmpty: Bool { text.isEmpty }
    /// Long enough to search: at least 2 code points.
    var isSearchable: Bool { codePoints >= Self.minimumCodePoints }
    /// Long enough to add substring matches: at least 3 code points.
    var matchesSubstrings: Bool { codePoints >= Self.substringMinimumCodePoints }

    /// `name : ("light"* AND "bolt"*)`, each word one quoted string with its quotes doubled;
    /// nil when the text holds no word.
    var prefixMatch: String? {
        guard !words.isEmpty else { return nil }
        let terms = words.map { "\"\($0.replacingOccurrences(of: "\"", with: "\"\""))\"*" }
        return "name : (\(terms.joined(separator: " AND ")))"
    }

    /// `%text%`, for `LIKE … ESCAPE '\'`.
    var containsPattern: String { "%\(Self.escapeLike(text))%" }
    /// `text%`, for `LIKE … ESCAPE '\'`.
    var startsWithPattern: String { "\(Self.escapeLike(text))%" }

    /// `%`, `_`, and `\` escaped with `\`, so a LIKE pattern matches them literally.
    static func escapeLike(_ text: String) -> String {
        var escaped = ""
        for character in text {
            if character == "%" || character == "_" || character == "\\" { escaped.append("\\") }
            escaped.append(character)
        }
        return escaped
    }
}
