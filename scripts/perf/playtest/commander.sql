-- The synthetic commander of the playtest resource fixture, written by perf.mjs through
-- `docker exec … psql` on the grimoire-validate database only. `:commander_id` is replaced by
-- its quoted identifier.
--
-- The committed catalog seed has no legendary creature the playtester's capability bundle
-- supports: the pattern providers exclude legendary cards, and only the hand-authored
-- providers match by name. This row is a textless 2/2 legendary creature named Grizzly Bears,
-- which the hand-authored "Grizzly Bears" capability claims by name alone, the same synthetic
-- card the readiness integration tests use. It has no print and touches no other table. The
-- real Grizzly Bears keeps its own row, so a name lookup of "Grizzly Bears" is ambiguous while
-- this row exists; the decks are therefore built from Oracle identifiers, never from text.
-- perf.mjs deletes the row after the run unless --keep-fixture.
SET client_encoding = 'UTF8';

INSERT INTO public.catalog_oracle_cards
    (id, game, provider, name, face_names, search_text, featured_print_id, print_count,
     standard_family_print_count, payload, inserted_at, updated_at)
VALUES (
    :commander_id, 'mtg', 'scryfall', 'Grizzly Bears', '{}', 'grizzly bears', NULL, 0, 0,
    jsonb_build_object(
        'layout', 'normal', 'name', 'Grizzly Bears', 'type_line', 'Legendary Creature — Bear',
        'mana_cost', '{1}{U}', 'cmc', 2.0, 'oracle_text', '', 'power', '2', 'toughness', '2',
        'keywords', '[]'::jsonb, 'color_identity', '["U"]'::jsonb,
        'legalities', jsonb_build_object('commander', 'legal')),
    TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00')
ON CONFLICT (id) DO NOTHING;

SELECT count(*)
FROM public.catalog_oracle_cards
WHERE id = :commander_id
  AND name = 'Grizzly Bears'
  AND payload ->> 'type_line' = 'Legendary Creature — Bear'
  AND print_count = 0;
