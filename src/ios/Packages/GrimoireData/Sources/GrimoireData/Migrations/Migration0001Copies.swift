// Migration 0001_copies (design, Interfaces): one row per physical copy, with the web's
// fields, limits, and values. A shipped migration never changes; a fix is a new migration.
// SQLite's length() and GLOB stop at a NUL, so the fixed-length columns also check their
// byte length, and the free-text columns refuse a NUL outright.
import GRDB

enum Migration0001Copies {
    static let migration = UserMigration(identifier: "0001_copies") { db in
        try db.execute(sql: """
            CREATE TABLE copies (
              id               TEXT PRIMARY KEY NOT NULL
                               CHECK (length(id) = 36 AND length(CAST(id AS BLOB)) = 36 AND id = lower(id)),
              game             TEXT NOT NULL DEFAULT 'mtg'
                               CHECK (game IN ('mtg', 'pokemon', 'lorcana', 'yugioh', 'other')),
              name             TEXT NOT NULL
                               CHECK (length(name) BETWEEN 1 AND 255 AND instr(name, char(0)) = 0),
              set_code         TEXT
                               CHECK (set_code IS NULL OR (length(set_code) BETWEEN 1 AND 255 AND set_code = upper(set_code)
                                                           AND instr(set_code, char(0)) = 0)),
              collector_number TEXT
                               CHECK (collector_number IS NULL OR (length(collector_number) BETWEEN 1 AND 255
                                                                   AND instr(collector_number, char(0)) = 0)),
              catalog_print_id TEXT
                               CHECK (catalog_print_id IS NULL OR (length(catalog_print_id) = 36 AND length(CAST(catalog_print_id AS BLOB)) = 36
                                                                   AND catalog_print_id = lower(catalog_print_id))),
              finish           TEXT NOT NULL
                               CHECK (finish IN ('nonfoil', 'foil', 'etched', 'unknown')),
              condition        TEXT NOT NULL DEFAULT 'near_mint'
                               CHECK (condition IN ('mint', 'near_mint', 'light_played', 'moderately_played', 'heavily_played', 'damaged')),
              notes            TEXT
                               CHECK (notes IS NULL OR (length(notes) BETWEEN 1 AND 255 AND instr(notes, char(0)) = 0)),
              inserted_at      TEXT NOT NULL
                               CHECK (inserted_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T[0-9][0-9]:[0-9][0-9]:[0-9][0-9]Z'
                                      AND length(CAST(inserted_at AS BLOB)) = 20),
              updated_at       TEXT NOT NULL
                               CHECK (updated_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T[0-9][0-9]:[0-9][0-9]:[0-9][0-9]Z'
                                      AND length(CAST(updated_at AS BLOB)) = 20)
            ) STRICT;

            CREATE INDEX copies_catalog_print_id ON copies (catalog_print_id);
            CREATE INDEX copies_name ON copies (name);
            """)
    }
}
