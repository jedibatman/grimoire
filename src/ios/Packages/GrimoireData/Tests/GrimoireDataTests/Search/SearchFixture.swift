// A small catalog for catalog search, written with CatalogStore.schemaSQL() and a matching
// manifest in a temporary folder. Every name, set, text, and symbol description is invented;
// none of it is Scryfall's. The symbol and icon links only name bundled images; nothing fetches
// them. Oracle keys follow the schema's rule: 1..n in (name, id) code-point order.
import Foundation
import GRDB
@testable import GrimoireData

struct SearchFixture {
    struct Print {
        let id: UUID, setCode: String, number: String, releasedAt: String?, rarity: String, layout: String
    }

    struct Card {
        let id: UUID, name: String, layout: String, manaCost: String?, typeLine: String?, oracleText: String?
        let colors: String, identity: String
        let prints: [Print]
    }

    /// The two-word card: three prints in two sets and two rarities. qxa #12 is a common from
    /// 2010; qxb #7 is a rare from 2015; qxb #300 is a common not released until 2099.
    static let lissomBolt = UUID(uuidString: "0c000000-0000-4000-8000-000000000001")!
    static let lissomBoltQxa = UUID(uuidString: "4c000000-0000-4000-8000-000000000011")!
    static let lissomBoltQxb = UUID(uuidString: "4c000000-0000-4000-8000-000000000012")!
    static let lissomBoltPreview = UUID(uuidString: "4c000000-0000-4000-8000-000000000013")!
    /// A name with a diacritic.
    static let lumenShard = UUID(uuidString: "0c000000-0000-4000-8000-000000000002")!
    /// A split card.
    static let alphaBeta = UUID(uuidString: "0c000000-0000-4000-8000-000000000003")!
    /// Only special prints: one in an `art_series` set, one in a promo set whose name says "ART Series".
    static let galleryStudy = UUID(uuidString: "0c000000-0000-4000-8000-000000000004")!
    /// One token-layout print, with a blank type line, Oracle text, and mana cost.
    static let sparkToken = UUID(uuidString: "0c000000-0000-4000-8000-000000000005")!
    /// The colourless card: m10 #146 (2009) and a newer special print in the art series set (2012).
    static let hollowIdol = UUID(uuidString: "0c000000-0000-4000-8000-000000000006")!
    static let hollowIdolM10 = UUID(uuidString: "4c000000-0000-4000-8000-000000000061")!
    static let hollowIdolArt = UUID(uuidString: "4c000000-0000-4000-8000-000000000062")!
    /// Mono-red.
    static let cinderImp = UUID(uuidString: "0c000000-0000-4000-8000-000000000007")!
    /// Red-green.
    static let emberWolf = UUID(uuidString: "0c000000-0000-4000-8000-000000000008")!
    /// Its Oracle text holds `zephyrine`, which no name holds.
    static let quietWard = UUID(uuidString: "0c000000-0000-4000-8000-000000000009")!
    static let oracleOnlyWord = "zephyrine"
    /// Ranking: the exact name `Murk Gale`, a name starting with it, and another prefix match.
    static let murkGale = UUID(uuidString: "0c000000-0000-4000-8000-000000000010")!
    static let murkGalewalker = UUID(uuidString: "0c000000-0000-4000-8000-000000000011")!
    static let galeOfTheMurk = UUID(uuidString: "0c000000-0000-4000-8000-000000000012")!
    /// Holds `bolt` only inside a word.
    static let zarnbolt = UUID(uuidString: "0c000000-0000-4000-8000-000000000013")!
    /// Starts with `bolt`, so `bolt` matches it both as a prefix and as a substring.
    static let boltcallerRite = UUID(uuidString: "0c000000-0000-4000-8000-000000000014")!
    /// A name with an underscore, for literal `_` in substring matches.
    static let halfPriceRelic = UUID(uuidString: "0c000000-0000-4000-8000-000000000015")!
    /// A `Legendary Creature — Elf Druid`.
    static let thessa = UUID(uuidString: "0c000000-0000-4000-8000-000000000016")!
    /// Its only print is in a `memorabilia` set.
    static let keepsakeGolem = UUID(uuidString: "0c000000-0000-4000-8000-000000000017")!
    /// Its only print has layout `art_series`, in an ordinary expansion.
    static let sketchPhantom = UUID(uuidString: "0c000000-0000-4000-8000-000000000018")!
    /// A token-layout print with a real type line and text, so not special.
    static let gizmoWhelp = UUID(uuidString: "0c000000-0000-4000-8000-000000000019")!
    /// Sixty cards named `Pebble 01` to `Pebble 60`, for paging.
    static let pebbles: [UUID] = (1...60).map { UUID(uuidString: String(format: "0c000000-0000-4000-8000-%012ld", 1_000 + $0))! }

    /// m10 and qxa have icon links that name a bundled image; tkx's is `http`, so it names none.
    static let sets: [(code: String, name: String, setType: String, releasedAt: String?, iconSVGURI: String?)] = [
        ("m10", "Invented Core", "core", "2009-07-17", "https://svgs.scryfall.io/sets/m10.svg?1796014800"),
        ("qxa", "Invented Quarry", "expansion", "2010-02-05", "https://svgs.scryfall.io/sets/qxa.svg?1796014800"),
        ("aqx", "Invented Gallery", "art_series", "2012-03-01", nil),
        ("pgx", "Invented Gallery ART Series Extras", "promo", "2012-03-01", nil),
        ("qxb", "Invented Quarry Two", "expansion", "2015-06-12", nil),
        ("tkx", "Invented Tokens", "token", "2016-01-15", "http://svgs.scryfall.io/sets/tkx.svg?1796014800"),
        ("mmx", "Invented Keepsakes", "memorabilia", nil, nil),
        ("emx", "Invented Empty Set", "expansion", "2020-05-01", nil),
        // No print. U+A7CE: the system's case data lower-cases it to U+A7CF, the web's table leaves it.
        ("qx\u{A7CE}", "Invented Case Set", "expansion", "2021-01-01", nil),
    ]

    static let symbols: [(symbol: String, english: String, svgURI: String)] = [
        ("{R}", "an invented red symbol", "https://svgs.scryfall.io/card-symbols/R.svg"),
        ("{G}", "an invented green symbol", "https://svgs.scryfall.io/card-symbols/G.svg"),
    ]

    private static func printRow(_ n: Int, _ set: String, _ number: String, _ released: String?, _ rarity: String = "common",
                              layout: String = "normal") -> Print {
        Print(id: UUID(uuidString: String(format: "4c000000-0000-4000-8000-%012ld", n))!, setCode: set, number: number,
              releasedAt: released, rarity: rarity, layout: layout)
    }

    static let cards: [Card] = [
        Card(id: lissomBolt, name: "Lissom Bolt", layout: "normal", manaCost: "{U}", typeLine: "Instant",
             oracleText: "Invented: tap target creature.", colors: "U", identity: "U",
             prints: [printRow(11, "qxa", "12", "2010-02-05"), printRow(12, "qxb", "7", "2015-06-12", "rare"),
                      printRow(13, "qxb", "300", "2099-01-01")]),
        Card(id: lumenShard, name: "Lúmen Shard", layout: "normal", manaCost: "{W}", typeLine: "Instant",
             oracleText: "Invented: gain 2 life.", colors: "W", identity: "W",
             prints: [printRow(21, "qxa", "3", "2010-02-05", "uncommon")]),
        Card(id: alphaBeta, name: "Alpha // Beta", layout: "split", manaCost: "{U} // {B}", typeLine: "Instant // Sorcery",
             oracleText: "Invented: draw a card.\n\nInvented: discard a card.", colors: "UB", identity: "UB",
             prints: [printRow(31, "qxb", "40", "2015-06-12", "mythic", layout: "split")]),
        Card(id: galleryStudy, name: "Gallery Study", layout: "art_series", manaCost: nil, typeLine: "Card // Card",
             oracleText: nil, colors: "", identity: "",
             prints: [printRow(41, "aqx", "1", "2012-03-01", "special", layout: "art_series"),
                      printRow(42, "pgx", "1", "2012-03-01", "special")]),
        Card(id: sparkToken, name: "Spark Token Imp", layout: "token", manaCost: " ", typeLine: nil,
             oracleText: "", colors: "", identity: "",
             prints: [printRow(51, "tkx", "2", "2016-01-15", layout: "token")]),
        Card(id: hollowIdol, name: "Hollow Idol", layout: "normal", manaCost: "{3}", typeLine: "Artifact Creature — Golem",
             oracleText: "Invented: this cannot block.", colors: "", identity: "",
             prints: [printRow(61, "m10", "146", "2009-07-17", "uncommon"), printRow(62, "aqx", "5", "2012-03-01", "special")]),
        Card(id: cinderImp, name: "Cinder Imp", layout: "normal", manaCost: "{1}{R}", typeLine: "Creature — Imp",
             oracleText: "Invented: haste.", colors: "R", identity: "R",
             prints: [printRow(71, "qxa", "20", "2010-02-05")]),
        Card(id: emberWolf, name: "Ember Wolf", layout: "normal", manaCost: "{R}{G}", typeLine: "Creature — Wolf",
             oracleText: "Invented: trample.", colors: "RG", identity: "RG",
             prints: [printRow(81, "qxb", "90", "2015-06-12", "bonus")]),
        Card(id: quietWard, name: "Quiet Ward", layout: "normal", manaCost: "{1}{W}", typeLine: "Enchantment",
             oracleText: "Invented: whenever a zephyrine enters, gain 1 life.", colors: "W", identity: "W",
             prints: [printRow(91, "qxa", "8", "2010-02-05")]),
        Card(id: murkGale, name: "Murk Gale", layout: "normal", manaCost: "{2}{U}", typeLine: "Sorcery",
             oracleText: "Invented: return a creature.", colors: "U", identity: "U",
             prints: [printRow(101, "qxa", "30", "2010-02-05")]),
        Card(id: murkGalewalker, name: "Murk Galewalker", layout: "normal", manaCost: "{3}{U}", typeLine: "Creature — Elemental",
             oracleText: "Invented: flying.", colors: "U", identity: "U",
             prints: [printRow(111, "qxa", "31", "2010-02-05")]),
        Card(id: galeOfTheMurk, name: "Gale of the Murk", layout: "normal", manaCost: "{U}", typeLine: "Instant",
             oracleText: "Invented: scry 1.", colors: "U", identity: "U",
             prints: [printRow(121, "qxa", "32", "2010-02-05")]),
        Card(id: zarnbolt, name: "Zarnbolt", layout: "normal", manaCost: "{B}", typeLine: "Instant",
             oracleText: "Invented: a creature gets -1/-1.", colors: "B", identity: "B",
             prints: [printRow(131, "qxb", "60", "2015-06-12")]),
        Card(id: boltcallerRite, name: "Boltcaller Rite", layout: "normal", manaCost: "{1}{U}", typeLine: "Sorcery",
             oracleText: "Invented: draw two cards.", colors: "U", identity: "U",
             prints: [printRow(141, "qxb", "61", "2015-06-12")]),
        Card(id: halfPriceRelic, name: "Half_Price Relic", layout: "normal", manaCost: "{W}", typeLine: "Artifact",
             oracleText: "Invented: sacrifice it.", colors: "W", identity: "W",
             prints: [printRow(151, "qxb", "62", "2015-06-12")]),
        Card(id: thessa, name: "Thessa, Grove Elder", layout: "normal", manaCost: "{2}{G}",
             typeLine: "Legendary Creature — Elf Druid", oracleText: "Invented: add one green mana.", colors: "G", identity: "G",
             prints: [printRow(161, "qxb", "63", "2015-06-12", "mythic")]),
        Card(id: keepsakeGolem, name: "Keepsake Golem", layout: "normal", manaCost: "{4}", typeLine: "Artifact Creature — Golem",
             oracleText: "Invented: vigilance.", colors: "", identity: "B",
             prints: [printRow(171, "mmx", "1", "2013-01-01")]),
        Card(id: sketchPhantom, name: "Sketch Phantom", layout: "normal", manaCost: "{1}{B}", typeLine: "Creature — Spirit",
             oracleText: "Invented: menace.", colors: "B", identity: "B",
             prints: [printRow(181, "qxa", "40", "2010-02-05", layout: "art_series")]),
        Card(id: gizmoWhelp, name: "Gizmo Whelp", layout: "token", manaCost: nil, typeLine: "Token Artifact — Gizmo",
             oracleText: "Invented: sacrifice it to scry 1.", colors: "", identity: "B",
             prints: [printRow(191, "tkx", "9", "2016-01-15", layout: "token")]),
    ] + pebbles.enumerated().map { index, id in
        Card(id: id, name: String(format: "Pebble %02ld", index + 1), layout: "normal", manaCost: "{1}", typeLine: "Artifact",
             oracleText: "Invented.", colors: "", identity: "W",
             prints: [printRow(1_000 + index + 1, "qxa", "p\(index + 1)", "2010-02-05")])
    }

    /// The cards in Oracle key order: (name, id) by code point.
    static let cardsByKey: [Card] = cards.sorted { left, right in
        left.name.utf8.lexicographicallyPrecedes(right.name.utf8)
            || (left.name == right.name && left.id.uuidString.lowercased() < right.id.uuidString.lowercased())
    }

    /// The card's name.
    static func name(_ id: UUID) -> String { cards.first { $0.id == id }!.name }

    let folder: TemporaryFolder
    let catalog: CatalogStore

    init() throws {
        folder = try TemporaryFolder()
        let databaseURL = folder.url.appending(path: "catalog.sqlite")
        let manifestURL = folder.url.appending(path: "catalog-manifest.json")
        let printCount = Self.cards.reduce(0) { $0 + $1.prints.count }
        let queue = try DatabaseQueue(path: databaseURL.path)
        try queue.write { db in
            try db.execute(sql: try CatalogStore.schemaSQL())
            try Self.insertRows(db, printCount: printCount)
        }
        try queue.close()
        let manifest = """
            {
              "builder_version": 1,
              "catalog_bytes": 4096,
              "catalog_sha256": "\(String(repeating: "a", count: 64))",
              "counts": { "oracle_cards": \(Self.cards.count), "prints": \(printCount), "sets": \(Self.sets.count), "symbols": \(Self.symbols.count) },
              "format": "grimoire-ios-catalog",
              "schema_sha256": "\(String(repeating: "b", count: 64))",
              "schema_version": 1,
              "seed": {
                "cards_sha256": "\(String(repeating: "c", count: 64))",
                "generated_at": "2026-12-04T17:54:50Z",
                "manifest_sha256": "\(String(repeating: "d", count: 64))",
                "sets_sha256": "\(String(repeating: "e", count: 64))",
                "source_updated_at": "2026-11-27T10:06:22Z",
                "symbology_sha256": "\(String(repeating: "f", count: 64))"
              },
              "sqlite_version": "3.53.0"
            }

            """
        try Data(manifest.utf8).write(to: manifestURL)
        catalog = try CatalogStore(databaseURL: databaseURL, manifestURL: manifestURL)
    }

    private static func insertRows(_ db: Database, printCount: Int) throws {
        for set in sets {
            try db.execute(
                sql: """
                    INSERT INTO sets (code, name, set_type, released_at, parent_set_code, card_count, digital, icon_svg_uri)
                    VALUES (?, ?, ?, ?, NULL, 100, 0, ?)
                    """,
                arguments: [set.code, set.name, set.setType, set.releasedAt, set.iconSVGURI])
        }
        for (index, card) in cardsByKey.enumerated() {
            let key = index + 1
            try db.execute(
                sql: """
                    INSERT INTO oracle_cards (key, id, name, layout, mana_cost, mana_value, type_line, oracle_text, power,
                      toughness, loyalty, defense, colors, color_identity, keywords, legalities, reserved, print_count)
                    VALUES (?, ?, ?, ?, ?, 1.0, ?, ?, NULL, NULL, NULL, NULL, ?, ?, '[]', 'LL', 0, ?)
                    """,
                arguments: [key, card.id.uuidString.lowercased(), card.name, card.layout, card.manaCost, card.typeLine,
                            card.oracleText, card.colors, card.identity, card.prints.count])
            try db.execute(
                sql: "INSERT INTO oracle_search (rowid, name, type_line, oracle_text) VALUES (?, ?, ?, ?)",
                arguments: [key, card.name, card.typeLine, card.oracleText])
            for print in card.prints {
                try db.execute(
                    sql: """
                        INSERT INTO prints (id, oracle_key, name, set_code, collector_number, lang, released_at, rarity, layout,
                          artist, has_nonfoil, has_foil, has_etched, promo, digital, full_art, frame, border_color,
                          price_usd, price_usd_foil, price_usd_etched, price_eur, price_eur_foil, price_tix,
                          image_status, image_front, image_back)
                        VALUES (?, ?, ?, ?, ?, 'en', ?, ?, ?, 'An Invented Artist', 1, 0, 0, 0, 0, 0, '2015', 'black',
                          '0.10', NULL, NULL, NULL, NULL, NULL, 'missing', NULL, NULL)
                        """,
                    arguments: [print.id.uuidString.lowercased(), key, card.name, print.setCode, print.number,
                                print.releasedAt, print.rarity, print.layout])
            }
        }
        for symbol in symbols {
            try db.execute(
                sql: "INSERT INTO symbols (symbol, english, svg_uri, represents_mana, mana_value) VALUES (?, ?, ?, 1, 1.0)",
                arguments: [symbol.symbol, symbol.english, symbol.svgURI])
        }
        let info: [(String, String)] = [
            ("builder_version", "1"),
            ("legality_formats", "commander,modern"),
            ("oracle_count", String(cards.count)),
            ("print_count", String(printCount)),
            ("schema_version", "1"),
            ("seed_generated_at", "2026-12-04T17:54:50Z"),
            ("seed_manifest_sha256", String(repeating: "d", count: 64)),
            ("seed_source_updated_at", "2026-11-27T10:06:22Z"),
            ("set_count", String(sets.count)),
            ("symbol_count", String(symbols.count)),
        ]
        for (key, value) in info {
            try db.execute(sql: "INSERT INTO catalog_info (key, value) VALUES (?, ?)", arguments: [key, value])
        }
    }
}
