// Bundled symbol image names (change add-ios-symbol-and-print-images, Global Constraints,
// "Image Names"): `https://svgs.scryfall.io/card-symbols/<stem>.svg` is `CardSymbols/<stem>`
// and `https://svgs.scryfall.io/sets/<stem>.svg`, with any query, is `SetIcons/<stem>`, where
// `<stem>` is 1 to 32 of `A-Z`, `a-z`, `0-9`, `_`, `-`. `scripts/ios/symbol-images.mjs` names
// the committed images by the same rule; any other link has no image.
public enum SymbolImageName {
    /// `CardSymbols/WU` for a symbol's `svg_uri`, or nil when the link fails the rule.
    public static func cardSymbol(svgURI: String?) -> String? {
        guard let stem = stem(svgURI, folder: "card-symbols", allowsQuery: false) else { return nil }
        return "CardSymbols/" + stem
    }

    /// `SetIcons/m10` for a set's `icon_svg_uri`, or nil when the link fails the rule.
    public static func setIcon(svgURI: String?) -> String? {
        guard let stem = stem(svgURI, folder: "sets", allowsQuery: true) else { return nil }
        return "SetIcons/" + stem
    }

    /// The stem of `https://svgs.scryfall.io/<folder>/<stem>.svg`, then, when `allowsQuery`,
    /// nothing or `?` and anything; compared byte by byte, so no other text matches.
    private static func stem(_ uri: String?, folder: String, allowsQuery: Bool) -> String? {
        guard let uri else { return nil }
        let bytes = Array(uri.utf8)
        let prefix = Array("https://svgs.scryfall.io/\(folder)/".utf8)
        let suffix = Array(".svg".utf8)
        guard bytes.starts(with: prefix) else { return nil }
        let rest = bytes[prefix.count...]
        let stemEnd = rest.firstIndex { !isStemByte($0) } ?? rest.endIndex
        let stemCount = stemEnd - rest.startIndex
        guard (1...32).contains(stemCount), rest[stemEnd...].starts(with: suffix) else { return nil }
        let tail = rest[(stemEnd + suffix.count)...]
        guard tail.isEmpty || (allowsQuery && tail.first == UInt8(ascii: "?")) else { return nil }
        return String(decoding: rest[..<stemEnd], as: UTF8.self)
    }

    private static func isStemByte(_ byte: UInt8) -> Bool {
        switch byte {
        case UInt8(ascii: "A")...UInt8(ascii: "Z"), UInt8(ascii: "a")...UInt8(ascii: "z"),
             UInt8(ascii: "0")...UInt8(ascii: "9"), UInt8(ascii: "_"), UInt8(ascii: "-"): true
        default: false
        }
    }
}
