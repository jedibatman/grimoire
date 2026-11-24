-- Card names for the deck performance fixture. perf.mjs runs it read-only on the
-- grimoire-validate database and builds every deck list from its one JSON line; the decks
-- themselves are created through /app-api/decks, so nothing here writes.
-- `:commander_limit` and `:card_limit` are replaced by positive integers.
--
-- A name qualifies when it resolves by name alone to exactly one Oracle card under the same
-- rules as CatalogImportResolver.NameSql (names and face names, lowercased with whitespace
-- collapsed, art-series and memorabilia excluded), is plain ASCII the parser reads back as
-- the same name (no print hint, category, or adornment, and no leading `X ` that the card-line
-- pattern would read as a quantity suffix), and is legal in Commander.
-- Commanders are legendary creatures; cards are everything else. Both are in name order.
WITH named AS (
  SELECT c.id, regexp_replace(lower(c.name), '\s+', ' ', 'g') AS name_key
  FROM public.catalog_oracle_cards AS c
  WHERE c.game = 'mtg'
    AND c.provider = 'scryfall'
    AND coalesce(c.payload ->> 'layout', '') <> 'art_series'
    AND coalesce(c.payload ->> 'set_type', '') NOT IN ('art_series', 'memorabilia')
  UNION ALL
  SELECT c.id, regexp_replace(lower(face.face_name), '\s+', ' ', 'g')
  FROM public.catalog_oracle_cards AS c
  CROSS JOIN LATERAL unnest(c.face_names) AS face(face_name)
  WHERE c.game = 'mtg'
    AND c.provider = 'scryfall'
    AND coalesce(c.payload ->> 'layout', '') <> 'art_series'
    AND coalesce(c.payload ->> 'set_type', '') NOT IN ('art_series', 'memorabilia')
),
unique_keys AS (
  SELECT name_key
  FROM named
  GROUP BY name_key
  HAVING count(DISTINCT id) = 1
),
eligible AS (
  SELECT c.name,
         coalesce(c.payload ->> 'type_line', '') LIKE 'Legendary%Creature%' AS is_commander
  FROM public.catalog_oracle_cards AS c
  JOIN unique_keys AS k ON k.name_key = regexp_replace(lower(c.name), '\s+', ' ', 'g')
  WHERE c.game = 'mtg'
    AND c.provider = 'scryfall'
    AND coalesce(c.payload ->> 'layout', '') <> 'art_series'
    AND coalesce(c.payload ->> 'set_type', '') NOT IN ('art_series', 'memorabilia')
    AND c.payload -> 'legalities' ->> 'commander' = 'legal'
    AND c.name ~ '^[A-Za-z][A-Za-z0-9'',-]*( [A-Za-z0-9'',-]+)*$'
    AND c.name !~ '^[Xx] '
)
SELECT jsonb_build_object(
  'commanders', (SELECT coalesce(jsonb_agg(name ORDER BY name COLLATE "C"), '[]'::jsonb)
                 FROM (SELECT name FROM eligible WHERE is_commander ORDER BY name COLLATE "C" LIMIT :commander_limit) AS picked),
  'cards', (SELECT coalesce(jsonb_agg(name ORDER BY name COLLATE "C"), '[]'::jsonb)
            FROM (SELECT name FROM eligible WHERE NOT is_commander ORDER BY name COLLATE "C" LIMIT :card_limit) AS picked)
)::text;
