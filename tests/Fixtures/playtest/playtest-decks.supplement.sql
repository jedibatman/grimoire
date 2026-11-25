-- Playtest supplement, data only, loaded on the playtest browser servers after
-- tests/Fixtures/catalog/catalog.v1.data.sql and tests/Fixtures/decks/deck-catalog.supplement.sql.
--
-- It adds one synthetic card the capability bundle supports as a commander: a legendary vanilla
-- "Grizzly Bears" (blue identity, 2/2), Oracle id e0000000-0000-4000-8000-000000000001 and print
-- id e0000000-0000-4000-8000-000000001001 in the invented set GLM (Gloamwood Trials). With the
-- catalog fixture's Island it makes a ready Commander deck from import text alone:
--
--   Commander
--   1 Grizzly Bears
--
--   99 Island
--
-- It seeds no users and no decks. Browser tests run in parallel against one server whose
-- playtest store caps live sessions per user, so each test signs in a fresh user and imports its
-- own ready, blocked, and non-Commander decks (src/frontend/e2e/support/playtest.ts).
--
-- It holds no psql meta-commands, roles, or grants, and creates, alters, and drops no object.
-- Filler, identical on every load: every inserted_at and updated_at is 2026-01-15 00:00:00.

SET client_encoding = 'UTF8';
SET standard_conforming_strings = on;

INSERT INTO public.catalog_oracle_cards
    (id, game, provider, name, face_names, search_text, featured_print_id, print_count,
     standard_family_print_count, payload, inserted_at, updated_at)
VALUES
(
    'e0000000-0000-4000-8000-000000000001',
    'mtg',
    'scryfall',
    'Grizzly Bears',
    '{}'::character varying(255)[],
    'grizzly bears',
    'e0000000-0000-4000-8000-000000001001',
    1,
    0,
    '{"border_color": "black", "cmc": 2.0, "collector_number": "201", "color_identity": ["U"], "colors": ["U"], "digital": false, "finishes": ["nonfoil"], "frame": "2015", "games": ["paper"], "id": "e0000000-0000-4000-8000-000000001001", "keywords": [], "lang": "en", "layout": "normal", "legalities": {"commander": "legal"}, "mana_cost": "{1}{U}", "name": "Grizzly Bears", "object": "card", "oracle_id": "e0000000-0000-4000-8000-000000000001", "oracle_text": "", "power": "2", "prices": {"usd": "0.25"}, "rarity": "common", "released_at": "2024-02-02", "set": "glm", "set_name": "Gloamwood Trials", "set_type": "expansion", "toughness": "2", "type_line": "Legendary Creature — Bear"}'::jsonb,
    TIMESTAMP '2026-01-15 00:00:00',
    TIMESTAMP '2026-01-15 00:00:00');

INSERT INTO public.catalog_prints
    (id, oracle_card_id, game, provider, name, face_names, set_code, set_name, collector_number,
     released_at, set_type, layout, rarity, scryfall_uri, image_uri, search_text, parent_set_code,
     icon_svg_uri, standard_release_root_code, is_standard_family_print, is_variation,
     variation_of_print_id, variation_root_print_id, price_usd, price_usd_foil, price_usd_etched,
     price_eur, price_eur_foil, price_tix, is_nonfoil_available, is_foil_available,
     is_etched_available, payload, inserted_at, updated_at)
VALUES
(
    'e0000000-0000-4000-8000-000000001001',
    'e0000000-0000-4000-8000-000000000001',
    'mtg',
    'scryfall',
    'Grizzly Bears',
    '{}'::character varying(255)[],
    'GLM',
    'Gloamwood Trials',
    '201',
    DATE '2024-02-02',
    'expansion',
    'normal',
    'common',
    NULL,
    NULL,
    'grizzly bears',
    NULL,
    NULL,
    NULL,
    false,
    false,
    NULL,
    'e0000000-0000-4000-8000-000000001001',
    0.25,
    NULL,
    NULL,
    NULL,
    NULL,
    NULL,
    true,
    false,
    false,
    '{"border_color": "black", "cmc": 2.0, "collector_number": "201", "color_identity": ["U"], "colors": ["U"], "digital": false, "finishes": ["nonfoil"], "frame": "2015", "games": ["paper"], "id": "e0000000-0000-4000-8000-000000001001", "keywords": [], "lang": "en", "layout": "normal", "legalities": {"commander": "legal"}, "mana_cost": "{1}{U}", "name": "Grizzly Bears", "object": "card", "oracle_id": "e0000000-0000-4000-8000-000000000001", "oracle_text": "", "power": "2", "prices": {"usd": "0.25"}, "rarity": "common", "released_at": "2024-02-02", "set": "glm", "set_name": "Gloamwood Trials", "set_type": "expansion", "toughness": "2", "type_line": "Legendary Creature — Bear"}'::jsonb,
    TIMESTAMP '2026-01-15 00:00:00',
    TIMESTAMP '2026-01-15 00:00:00');
