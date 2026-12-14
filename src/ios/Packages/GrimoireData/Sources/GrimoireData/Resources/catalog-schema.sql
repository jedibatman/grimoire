CREATE TABLE catalog_info (
  key   TEXT PRIMARY KEY,
  value TEXT NOT NULL
) STRICT, WITHOUT ROWID;
-- keys: schema_version, builder_version, seed_generated_at, seed_source_updated_at,
--       seed_manifest_sha256, legality_formats (comma-separated, code-point order),
--       oracle_count, print_count, set_count, symbol_count (decimal text, counted from the inserted rows)

CREATE TABLE sets (
  code            TEXT PRIMARY KEY,                 -- Scryfall code, lower case
  name            TEXT NOT NULL,
  set_type        TEXT,
  released_at     TEXT,                             -- YYYY-MM-DD
  parent_set_code TEXT,
  card_count      INTEGER,
  digital         INTEGER NOT NULL CHECK (digital IN (0, 1)),
  icon_svg_uri    TEXT
) STRICT, WITHOUT ROWID;

CREATE TABLE oracle_cards (
  key            INTEGER PRIMARY KEY,               -- 1..n in (name, id) code-point order; FTS row id
  id             TEXT NOT NULL UNIQUE,              -- Scryfall oracle_id, lower case
  name           TEXT NOT NULL,
  layout         TEXT NOT NULL,
  mana_cost      TEXT,
  mana_value     REAL,
  type_line      TEXT,
  oracle_text    TEXT,
  power          TEXT,
  toughness      TEXT,
  loyalty        TEXT,
  defense        TEXT,
  colors         TEXT NOT NULL,                     -- letters in WUBRG order; '' when colourless
  color_identity TEXT NOT NULL,
  keywords       TEXT NOT NULL,                     -- JSON array, seed order
  legalities     TEXT NOT NULL,                     -- one of L N R B per legality_formats entry
  reserved       INTEGER NOT NULL CHECK (reserved IN (0, 1)),
  print_count    INTEGER NOT NULL CHECK (print_count >= 1)
) STRICT;

CREATE TABLE oracle_faces (
  oracle_key  INTEGER NOT NULL REFERENCES oracle_cards (key),
  face_index  INTEGER NOT NULL CHECK (face_index >= 0),
  name        TEXT NOT NULL,
  mana_cost   TEXT,
  type_line   TEXT,
  oracle_text TEXT,
  power       TEXT,
  toughness   TEXT,
  loyalty     TEXT,
  defense     TEXT,
  PRIMARY KEY (oracle_key, face_index)
) STRICT, WITHOUT ROWID;

CREATE TABLE prints (
  id               TEXT PRIMARY KEY,                -- Scryfall card id, lower case
  oracle_key       INTEGER NOT NULL REFERENCES oracle_cards (key),
  name             TEXT NOT NULL,
  set_code         TEXT NOT NULL REFERENCES sets (code),
  collector_number TEXT NOT NULL,
  lang             TEXT NOT NULL,
  released_at      TEXT,
  rarity           TEXT,
  layout           TEXT NOT NULL,
  artist           TEXT,
  has_nonfoil      INTEGER NOT NULL CHECK (has_nonfoil IN (0, 1)),
  has_foil         INTEGER NOT NULL CHECK (has_foil IN (0, 1)),
  has_etched       INTEGER NOT NULL CHECK (has_etched IN (0, 1)),
  promo            INTEGER NOT NULL CHECK (promo IN (0, 1)),
  digital          INTEGER NOT NULL CHECK (digital IN (0, 1)),
  full_art         INTEGER NOT NULL CHECK (full_art IN (0, 1)),
  frame            TEXT,
  border_color     TEXT,
  price_usd        TEXT,                            -- decimal text as the seed gives it
  price_usd_foil   TEXT,
  price_usd_etched TEXT,
  price_eur        TEXT,
  price_eur_foil   TEXT,
  price_tix        TEXT,
  image_status     TEXT,
  image_front      TEXT,                            -- `normal` URL of the card or its first face
  image_back       TEXT                             -- `normal` URL of the second face, when faces have images
) STRICT, WITHOUT ROWID;

CREATE INDEX prints_by_oracle ON prints (oracle_key, released_at DESC, id);
CREATE INDEX prints_by_set_number ON prints (set_code, collector_number);

CREATE TABLE symbols (
  symbol          TEXT PRIMARY KEY,
  english         TEXT NOT NULL,
  svg_uri         TEXT,
  represents_mana INTEGER NOT NULL CHECK (represents_mana IN (0, 1)),
  mana_value      REAL
) STRICT, WITHOUT ROWID;

CREATE VIRTUAL TABLE oracle_search USING fts5 (
  name, type_line, oracle_text,
  content = '',
  tokenize = 'unicode61 remove_diacritics 2',
  prefix = '2 3'
);

PRAGMA user_version = 1;
