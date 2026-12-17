// Reading the symbol table (change add-ios-symbol-and-print-images, Decision 3): every row of
// the bundled catalog's `symbols`, with its image name, and every set whose icon link names a
// bundled image. `symbols()` stays for its own test; the app reads this instead.
import GRDB

extension CatalogSearch {
    /// The catalog's card symbols and set images, read in one pass.
    public func symbolTable() async throws -> CatalogSymbolTable {
        try await catalog.database.read { db in
            let symbols = try Row.fetchAll(db, sql: "SELECT symbol, english, svg_uri FROM symbols").map { row in
                CardSymbol(
                    symbol: row["symbol"], english: row["english"],
                    imageName: SymbolImageName.cardSymbol(svgURI: row["svg_uri"]))
            }
            var setImageNames: [String: String] = [:]
            for row in try Row.fetchAll(db, sql: "SELECT code, icon_svg_uri FROM sets WHERE icon_svg_uri IS NOT NULL") {
                if let imageName = SymbolImageName.setIcon(svgURI: row["icon_svg_uri"]) {
                    setImageNames[TextCase.lower(row["code"])] = imageName
                }
            }
            return CatalogSymbolTable(symbols: symbols, setImageNames: setImageNames)
        }
    }
}
