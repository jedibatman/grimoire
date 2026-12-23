// The web's text rules, shared by the backup and ManaBox importers (design, Decision 3): one
// fixed trim set, the compare the web's OrdinalIgnoreCase makes, and the keys of its
// DeckImportKeys. Case mappings come from GrimoireData's TextCase, never from Foundation or the
// system's Unicode data. Every rule works on Unicode scalars, not Characters: a Character joins
// a space to the combining mark after it.
import GrimoireData

public enum PortabilityText {
    /// The 25 code points a trim removes, the Unicode `White_Space` set. U+001C to U+001F,
    /// U+180E, U+200B, and U+FEFF are not in it.
    public static let trimSet: Set<Unicode.Scalar> = [
        "\u{9}", "\u{A}", "\u{B}", "\u{C}", "\u{D}", "\u{20}", "\u{85}", "\u{A0}", "\u{1680}",
        "\u{2000}", "\u{2001}", "\u{2002}", "\u{2003}", "\u{2004}", "\u{2005}", "\u{2006}", "\u{2007}", "\u{2008}",
        "\u{2009}", "\u{200A}", "\u{2028}", "\u{2029}", "\u{202F}", "\u{205F}", "\u{3000}",
    ]

    /// The text without the trim set's code points at either end: the backup's trim and the
    /// ManaBox field trim.
    public static func trimmed(_ text: String) -> String {
        let scalars = text.unicodeScalars
        guard let first = scalars.firstIndex(where: { !trimSet.contains($0) }),
              let last = scalars.lastIndex(where: { !trimSet.contains($0) })
        else { return "" }
        return String(scalars[first...last])
    }

    /// Whether both are nil or hold the same code points. Swift's `==` also takes canonically
    /// equivalent texts, such as `é` as one code point and as two, as equal; the web never does.
    static func isSame(_ a: String?, _ b: String?) -> Bool {
        switch (a, b) {
        case (nil, nil): true
        case let (a?, b?): a.utf8.elementsEqual(b.utf8)
        default: false
        }
    }

    public static func codePointCount(_ text: String) -> Int { text.unicodeScalars.count }

    /// The web's `StringComparer.OrdinalIgnoreCase`: scalar by scalar after the simple upper
    /// case, except that U+017F is left as it is, so `ſet code` is not `Set code`.
    public static func equalsIgnoringCase(_ a: String, _ b: String) -> Bool {
        a.unicodeScalars.elementsEqual(b.unicodeScalars) { $0 == $1 || folded($0).elementsEqual(folded($1)) }
    }

    private static func folded(_ scalar: Unicode.Scalar) -> String.UnicodeScalarView {
        let text = String(scalar)
        return (scalar == "\u{17F}" ? text : TextCase.upperSimple(text)).unicodeScalars
    }

    /// `DeckImportKeys.Name`: trimmed, lower case, each spaced `/` or `//` written ` // `, and
    /// each run of ASCII whitespace written as one space.
    public static func nameKey(_ text: String) -> String {
        collapsingASCIIWhitespace(spacingSeparators(TextCase.lower(trimmed(text))))
    }

    /// `DeckImportKeys.SetCode`: trimmed, upper case.
    public static func setCodeKey(_ text: String) -> String {
        TextCase.upper(trimmed(text))
    }

    /// `DeckImportKeys.CollectorNumber`: trimmed, without its leading `#` characters, lower case.
    public static func collectorNumberKey(_ text: String) -> String {
        TextCase.lower(String(trimmed(text).unicodeScalars.drop { $0 == "#" }))
    }

    /// `DeckImportKeys.IsPresent`: whether the text holds something besides the trim set.
    public static func isPresent(_ text: String?) -> Bool {
        text?.unicodeScalars.contains { !trimSet.contains($0) } ?? false
    }

    /// Rewrites every whitespace run, one or two `/`, and whitespace run to ` // `, leftmost
    /// first. Whether a match starts inside a whitespace run depends only on what follows the
    /// run, so each run is tried once, from its start. The result grows by one scalar at a time:
    /// a scalar view's `append(contentsOf:)` copies the whole view.
    private static func spacingSeparators(_ text: String) -> String {
        let scalars = Array(text.unicodeScalars)
        guard scalars.contains("/") else { return text }

        func endOfWhitespace(from start: Int) -> Int {
            scalars[start...].firstIndex { !trimSet.contains($0) } ?? scalars.count
        }

        var result = String.UnicodeScalarView()
        var index = 0
        while index < scalars.count {
            let runEnd = endOfWhitespace(from: index)
            guard runEnd > index else {
                result.append(scalars[index])
                index += 1
                continue
            }
            // Two slashes then whitespace, or one: with `/` after two, neither matches.
            var slashEnd = runEnd
            while slashEnd < scalars.count, slashEnd < runEnd + 2, scalars[slashEnd] == "/" { slashEnd += 1 }
            let separatorEnd = endOfWhitespace(from: slashEnd)
            if slashEnd > runEnd, separatorEnd > slashEnd {
                for scalar in " // ".unicodeScalars { result.append(scalar) }
                index = separatorEnd
            } else {
                for scalar in scalars[index..<runEnd] { result.append(scalar) }
                index = runEnd
            }
        }
        return String(result)
    }

    private static func collapsingASCIIWhitespace(_ text: String) -> String {
        var result = String.UnicodeScalarView()
        var inRun = false
        for scalar in text.unicodeScalars {
            let isSpace = scalar == " " || ("\u{9}"..."\u{D}").contains(scalar)
            if !isSpace {
                result.append(scalar)
            } else if !inRun {
                result.append(" ")
            }
            inRun = isSpace
        }
        return String(result)
    }
}
