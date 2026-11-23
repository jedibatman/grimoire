-- Collection read fixture, data only, for collection shape manifest v1.
--
-- Two harness users and the first user's collection groups, loaded into a database that `migrate`
-- has already given the v1 collection shape (public.cards, Phoenix's exact columns) and that the
-- catalog read fixture (tests/Fixtures/catalog/catalog.v3.data.sql) has already filled: the
-- catalog-backed rows reference that fixture's prints. It creates, alters, and drops no persistent
-- object, and holds no psql meta-commands, roles, or grants. src/frontend/e2e/support/stack.ts
-- loads it through psql as the target migration role, after `migrate` and the catalog fixture.
--
-- Rows are copies: each holds quantity 1, and a group is the copies of one owner that share game,
-- name, set_code, collector_number, finish, condition, notes, and catalog_print_id. A catalog-backed
-- copy stores its print's name, set code, and collector number, as the collection writes them.
--
-- Users (confirmed accounts, as a completed magic-link sign-in leaves them):
--   collection-fixture-a@example.test  70000000-0000-4000-8000-00000000000a, owns every group;
--   collection-fixture-b@example.test  70000000-0000-4000-8000-00000000000b, owns nothing.
--
-- Groups of the first user, by representative (lowest) copy id:
--   71000000-...-000000000001  catalog-backed: Lightning Bolt (TLE #32), foil, near mint;
--   71000000-...-000000000002  catalog-backed, `unknown` finish: Fire // Ice (MH2 #290), which
--                              advertises nonfoil, foil, and etched;
--   71000000-...-000000000003  print-less MTG: Counterspell (7ED #67), nonfoil, light played,
--                              so editing it asks for re-identification;
--   71000000-...-000000000004  manual: Pikachu (Pokemon, BS #58), nonfoil, near mint;
--   71000000-...-000000000005  three copies (…05, …06, …07): Wastes (FIN #309), nonfoil, near
--                              mint, notes "Trade binder", for the delete dialog.
--
-- Fixture users are read-only across the browser matrix; journeys that change data use fresh users.

SET client_encoding = 'UTF8';
SET standard_conforming_strings = on;

INSERT INTO public.users (id, email, confirmed_at, inserted_at, updated_at) VALUES
    ('70000000-0000-4000-8000-00000000000a', 'collection-fixture-a@example.test', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00'),
    ('70000000-0000-4000-8000-00000000000b', 'collection-fixture-b@example.test', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00');

INSERT INTO public.cards (id, user_id, game, name, set_code, collector_number, quantity, condition, finish, notes, catalog_print_id, inserted_at, updated_at) VALUES
    -- Catalog-backed.
    ('71000000-0000-4000-8000-000000000001', '70000000-0000-4000-8000-00000000000a', 'mtg', 'Lightning Bolt', 'TLE', '32', 1, 'near_mint', 'foil', NULL, '6881d7c8-5bb7-4f8c-9f03-50fb1309d9c8', TIMESTAMP '2026-02-01 12:00:01', TIMESTAMP '2026-02-01 12:00:01'),
    -- Catalog-backed with the legacy `unknown` finish.
    ('71000000-0000-4000-8000-000000000002', '70000000-0000-4000-8000-00000000000a', 'mtg', 'Fire // Ice', 'MH2', '290', 1, 'near_mint', 'unknown', 'Legacy import', '0e09b054-4d33-4a12-bf2a-9b0009f33044', TIMESTAMP '2026-02-01 12:00:02', TIMESTAMP '2026-02-01 12:00:02'),
    -- Print-less MTG.
    ('71000000-0000-4000-8000-000000000003', '70000000-0000-4000-8000-00000000000a', 'mtg', 'Counterspell', '7ED', '67', 1, 'light_played', 'nonfoil', NULL, NULL, TIMESTAMP '2026-02-01 12:00:03', TIMESTAMP '2026-02-01 12:00:03'),
    -- Manual.
    ('71000000-0000-4000-8000-000000000004', '70000000-0000-4000-8000-00000000000a', 'pokemon', 'Pikachu', 'BS', '58', 1, 'near_mint', 'nonfoil', NULL, NULL, TIMESTAMP '2026-02-01 12:00:04', TIMESTAMP '2026-02-01 12:00:04'),
    -- Three copies of one catalog-backed group.
    ('71000000-0000-4000-8000-000000000005', '70000000-0000-4000-8000-00000000000a', 'mtg', 'Wastes', 'FIN', '309', 1, 'near_mint', 'nonfoil', 'Trade binder', 'c61feafd-ef09-437c-a12c-fd7d6cb8c15a', TIMESTAMP '2026-02-01 12:00:05', TIMESTAMP '2026-02-01 12:00:05'),
    ('71000000-0000-4000-8000-000000000006', '70000000-0000-4000-8000-00000000000a', 'mtg', 'Wastes', 'FIN', '309', 1, 'near_mint', 'nonfoil', 'Trade binder', 'c61feafd-ef09-437c-a12c-fd7d6cb8c15a', TIMESTAMP '2026-02-01 12:00:05', TIMESTAMP '2026-02-01 12:00:05'),
    ('71000000-0000-4000-8000-000000000007', '70000000-0000-4000-8000-00000000000a', 'mtg', 'Wastes', 'FIN', '309', 1, 'near_mint', 'nonfoil', 'Trade binder', 'c61feafd-ef09-437c-a12c-fd7d6cb8c15a', TIMESTAMP '2026-02-01 12:00:05', TIMESTAMP '2026-02-01 12:00:05');
