// Migration 0010_catalog_print_overlay (change add-ios-catalog-and-collection, Decision 9):
// refreshed print values, one row per print, kept beside the immutable bundled catalog.
// Read only through EffectiveCatalog. A shipped migration never changes; a fix is a new one.
import GRDB

enum Migration0010CatalogPrintOverlay {
    static let migration = UserMigration(identifier: "0010_catalog_print_overlay") { db in
        try db.execute(sql: """
            CREATE TABLE catalog_print_overlay (
              print_id         TEXT PRIMARY KEY NOT NULL
                               CHECK (length(print_id) = 36 AND print_id = lower(print_id)),
              status           TEXT NOT NULL CHECK (status IN ('present', 'missing')),
              fetched_at       TEXT NOT NULL
                               CHECK (fetched_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T[0-9][0-9]:[0-9][0-9]:[0-9][0-9]Z'),
              has_nonfoil      INTEGER CHECK (has_nonfoil IS NULL OR has_nonfoil IN (0, 1)),
              has_foil         INTEGER CHECK (has_foil IS NULL OR has_foil IN (0, 1)),
              has_etched       INTEGER CHECK (has_etched IS NULL OR has_etched IN (0, 1)),
              price_usd        TEXT,
              price_usd_foil   TEXT,
              price_usd_etched TEXT,
              price_eur        TEXT,
              price_eur_foil   TEXT,
              price_tix        TEXT,
              image_status     TEXT,
              image_front      TEXT,
              image_back       TEXT,
              CHECK (
                (status = 'present' AND has_nonfoil IS NOT NULL AND has_foil IS NOT NULL AND has_etched IS NOT NULL)
                OR
                (status = 'missing' AND has_nonfoil IS NULL AND has_foil IS NULL AND has_etched IS NULL
                  AND price_usd IS NULL AND price_usd_foil IS NULL AND price_usd_etched IS NULL
                  AND price_eur IS NULL AND price_eur_foil IS NULL AND price_tix IS NULL
                  AND image_status IS NULL AND image_front IS NULL AND image_back IS NULL)
              )
            ) STRICT, WITHOUT ROWID;

            CREATE INDEX catalog_print_overlay_fetched_at ON catalog_print_overlay (fetched_at);
            """)
    }
}
