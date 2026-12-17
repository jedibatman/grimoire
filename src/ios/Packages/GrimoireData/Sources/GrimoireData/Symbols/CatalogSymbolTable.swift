// The symbol layer's rule (change add-ios-symbol-and-print-images, Decision 3): the bundled
// catalog's card symbols, each with its English text and bundled image name, and each set's
// image name. Text splits into words and symbols as the mana symbol view of change
// add-ios-catalog-and-collection split it: a brace pair whose text, braces included, is a listed symbol
// becomes that symbol; anything else, an unknown symbol or an unclosed brace included, stays as
// written, line breaks too. The app's symbol views draw what this decides.

/// One card symbol of the catalog's symbol list.
public struct CardSymbol: Sendable, Equatable {
    public let symbol: String        // "{W/U}", braces included
    public let english: String       // the symbol list's English text
    public let imageName: String?    // "CardSymbols/WU", or nil when the URL fails Image Names

    public init(symbol: String, english: String, imageName: String?) {
        self.symbol = symbol
        self.english = english
        self.imageName = imageName
    }
}

/// A run of text, or one listed symbol.
public enum SymbolSegment: Sendable, Equatable {
    case text(String)
    case symbol(CardSymbol)
}

public struct CatalogSymbolTable: Sendable, Equatable {
    /// No symbols and no sets: every text stays as written.
    public static let empty = CatalogSymbolTable(symbols: [], setImageNames: [:])

    private let symbols: [String: CardSymbol]
    private let setImageNames: [String: String]

    /// `setImageNames` maps a lower-case set code to its image name, `"m10"` to `"SetIcons/m10"`.
    /// A symbol listed twice keeps its last entry.
    public init(symbols: [CardSymbol], setImageNames: [String: String]) {
        self.symbols = Dictionary(symbols.map { ($0.symbol, $0) }, uniquingKeysWith: { _, last in last })
        self.setImageNames = setImageNames
    }

    /// The listed symbol `braced` names, braces included, matched exactly (`{w}` is not `{W}`).
    public func symbol(_ braced: String) -> CardSymbol? {
        symbols[braced]
    }

    /// `text` split into runs of text and the symbols the table lists.
    public func segments(_ text: String) -> [SymbolSegment] {
        var segments: [SymbolSegment] = []
        var pending = ""
        var rest = Substring(text)
        while let open = rest.firstIndex(of: "{") {
            guard let close = rest[open...].firstIndex(of: "}") else { break }
            let braced = String(rest[open...close])
            pending += rest[..<open]
            if let symbol = symbols[braced] {
                if !pending.isEmpty { segments.append(.text(pending)) }
                pending = ""
                segments.append(.symbol(symbol))
            } else {
                pending += braced
            }
            rest = rest[rest.index(after: close)...]
        }
        pending += rest
        if !pending.isEmpty { segments.append(.text(pending)) }
        return segments
    }

    /// What VoiceOver reads: the text with each symbol's English text, adjacent symbols apart by commas.
    public static func spokenText(_ segments: [SymbolSegment]) -> String {
        var spoken = ""
        var previousWasSymbol = false
        for segment in segments {
            switch segment {
            case .text(let text):
                spoken += text
                previousWasSymbol = false
            case .symbol(let symbol):
                if previousWasSymbol { spoken += ", " }
                spoken += symbol.english
                previousWasSymbol = true
            }
        }
        return spoken
    }

    /// The set's image name, its code matched lower-cased with `TextCase.lower`; nil when the
    /// set has no image.
    public func setImageName(for setCode: String) -> String? {
        setImageNames[TextCase.lower(setCode)]
    }
}
