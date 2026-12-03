-- Analytics read fixture, data only, for analytics shape manifest v1.
--
-- Four premium harness users, their collections, their value snapshots with positions, and a few
-- product events, loaded into a database that `migrate` has already given the v1 identity,
-- collection, and analytics shapes and that the catalog read fixture
-- (tests/Fixtures/catalog/catalog.v1.data.sql) has already filled: the catalog-backed cards
-- reference that fixture's prints, and the snapshot prices follow its USD prices. It creates,
-- alters, and drops no persistent object, and holds no psql meta-commands, roles, or grants.
-- src/frontend/e2e/support/stack.ts loads it through psql as the migration role, after `migrate`,
-- the catalog fixture, and the collection fixture.
--
-- Dates are relative to the UTC day the fixture loads, so every user's latest snapshot is dated
-- today and a dashboard load reports it as present ("Already current") without capturing. A run
-- that outlasts that UTC day re-dates these snapshots to the current day before each journey that
-- reads them (`redateAnalyticsFixture` in src/frontend/e2e/support/stack.ts).
-- Snapshots dated today are stamped with the load time; earlier ones at 12:00 on their date.
-- Product access is the persisted `premium` tier, set here directly; every other user (the
-- collection fixture users, the seeded administrator, fresh e2e users) is on the default `free`
-- tier.
--
-- Position keys are the v1 stable position keys of the cards' groups, so the positions match the
-- live collection: `v1`, the print id or `manual`, game, name, set code, collector number, notes,
-- finish, and condition, joined with U+0000 and hashed with SHA-256 as lowercase hex.
--
-- Users (confirmed premium accounts, as a completed magic-link sign-in leaves them):
--   analytics-fixture-history@example.test   72000000-0000-4000-8000-00000000000a
--     Five groups: Lightning Bolt (TLE #32) foil x1 and nonfoil x2, Wastes (FIN #309) nonfoil x3,
--     Fire // Ice (MH2 #290) with the `unknown` finish (missing finish), and a manual Pikachu
--     (Pokemon, BS #58; missing price). Four snapshots: 9 days ago (8.00), 2 days ago (21.50),
--     yesterday (23.08), and today (25.42). Against yesterday, today has one mover (the foil
--     Bolt, +2.85), one loser (Wastes, -0.51), and one unchanged position (the nonfoil Bolt).
--   analytics-fixture-single@example.test    72000000-0000-4000-8000-00000000000b
--     Two priced groups (nonfoil Bolt x1, Wastes x1) and one snapshot today (5.92): no prior
--     snapshot, so movers and losers are empty.
--   analytics-fixture-unpriced@example.test  72000000-0000-4000-8000-00000000000c
--     Two manual Pokemon groups (Pikachu, Charizard) and one snapshot today with no priced
--     position (0 of 2 groups priced).
--   analytics-fixture-empty@example.test     72000000-0000-4000-8000-00000000000d
--     No cards, and one empty snapshot today (no positions).
--
-- Product events (for the console's usage section; the window is the last seven days):
--   five inside the window from two users (the history and single users), and two older ones
--   from the history user, so recent rows older than the window are still listed.
--
-- Fixture users are read-only across the browser matrix; journeys that change data or the tier
-- use fresh users.

SET client_encoding = 'UTF8';
SET standard_conforming_strings = on;

INSERT INTO public.users (id, email, confirmed_at, product_tier, inserted_at, updated_at) VALUES
    ('72000000-0000-4000-8000-00000000000a', 'analytics-fixture-history@example.test', TIMESTAMP '2026-01-15 00:00:00', 'premium', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00'),
    ('72000000-0000-4000-8000-00000000000b', 'analytics-fixture-single@example.test', TIMESTAMP '2026-01-15 00:00:00', 'premium', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00'),
    ('72000000-0000-4000-8000-00000000000c', 'analytics-fixture-unpriced@example.test', TIMESTAMP '2026-01-15 00:00:00', 'premium', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00'),
    ('72000000-0000-4000-8000-00000000000d', 'analytics-fixture-empty@example.test', TIMESTAMP '2026-01-15 00:00:00', 'premium', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00');

-- Copies (quantity 1 each), stamped at noon on the day their group first appears in a snapshot.
INSERT INTO public.cards (id, user_id, game, name, set_code, collector_number, quantity, condition, finish, notes, catalog_print_id, inserted_at, updated_at)
SELECT card.id::uuid, card.user_id::uuid, card.game, card.name, card.set_code, card.collector_number, 1, 'near_mint',
       card.finish, NULL, card.catalog_print_id::uuid, at_noon, at_noon
FROM (VALUES
    -- History user.
    ('73000000-0000-4000-8000-000000000001', '72000000-0000-4000-8000-00000000000a', 'mtg', 'Lightning Bolt', 'TLE', '32', 'foil', '6881d7c8-5bb7-4f8c-9f03-50fb1309d9c8', 9),
    ('73000000-0000-4000-8000-000000000002', '72000000-0000-4000-8000-00000000000a', 'mtg', 'Lightning Bolt', 'TLE', '32', 'nonfoil', '6881d7c8-5bb7-4f8c-9f03-50fb1309d9c8', 2),
    ('73000000-0000-4000-8000-000000000003', '72000000-0000-4000-8000-00000000000a', 'mtg', 'Lightning Bolt', 'TLE', '32', 'nonfoil', '6881d7c8-5bb7-4f8c-9f03-50fb1309d9c8', 2),
    ('73000000-0000-4000-8000-000000000004', '72000000-0000-4000-8000-00000000000a', 'mtg', 'Wastes', 'FIN', '309', 'nonfoil', 'c61feafd-ef09-437c-a12c-fd7d6cb8c15a', 2),
    ('73000000-0000-4000-8000-000000000005', '72000000-0000-4000-8000-00000000000a', 'mtg', 'Wastes', 'FIN', '309', 'nonfoil', 'c61feafd-ef09-437c-a12c-fd7d6cb8c15a', 2),
    ('73000000-0000-4000-8000-000000000006', '72000000-0000-4000-8000-00000000000a', 'mtg', 'Wastes', 'FIN', '309', 'nonfoil', 'c61feafd-ef09-437c-a12c-fd7d6cb8c15a', 2),
    ('73000000-0000-4000-8000-000000000007', '72000000-0000-4000-8000-00000000000a', 'mtg', 'Fire // Ice', 'MH2', '290', 'unknown', '0e09b054-4d33-4a12-bf2a-9b0009f33044', 2),
    ('73000000-0000-4000-8000-000000000008', '72000000-0000-4000-8000-00000000000a', 'pokemon', 'Pikachu', 'BS', '58', 'nonfoil', NULL, 9),
    -- Single-snapshot user.
    ('73000000-0000-4000-8000-000000000011', '72000000-0000-4000-8000-00000000000b', 'mtg', 'Lightning Bolt', 'TLE', '32', 'nonfoil', '6881d7c8-5bb7-4f8c-9f03-50fb1309d9c8', 1),
    ('73000000-0000-4000-8000-000000000012', '72000000-0000-4000-8000-00000000000b', 'mtg', 'Wastes', 'FIN', '309', 'nonfoil', 'c61feafd-ef09-437c-a12c-fd7d6cb8c15a', 1),
    -- Unpriced user.
    ('73000000-0000-4000-8000-000000000021', '72000000-0000-4000-8000-00000000000c', 'pokemon', 'Pikachu', 'BS', '58', 'nonfoil', NULL, 1),
    ('73000000-0000-4000-8000-000000000022', '72000000-0000-4000-8000-00000000000c', 'pokemon', 'Charizard', 'BS', '4', 'nonfoil', NULL, 1)
) AS card (id, user_id, game, name, set_code, collector_number, finish, catalog_print_id, days_ago)
CROSS JOIN LATERAL (SELECT ((timezone('utc', now()))::date - card.days_ago) + TIME '12:00' AS at_noon) AS stamp;

INSERT INTO public.collection_value_snapshots (id, user_id, snapshot_date, capture_source, total_value_usd, total_copies, unique_cards, priced_groups, missing_finish_groups, missing_price_groups, inserted_at, updated_at)
SELECT snapshot.id::uuid, snapshot.user_id::uuid, dated.snapshot_date, snapshot.capture_source, snapshot.total_value_usd,
       snapshot.total_copies, snapshot.unique_cards, snapshot.priced_groups, snapshot.missing_finish_groups,
       snapshot.missing_price_groups, dated.stamped_at, dated.stamped_at
FROM (VALUES
    -- History user.
    ('74000000-0000-4000-8000-000000000001', '72000000-0000-4000-8000-00000000000a', 9, 'collection_create', 8.00, 2, 2, 1, 0, 1),
    ('74000000-0000-4000-8000-000000000002', '72000000-0000-4000-8000-00000000000a', 2, 'collection_update', 21.50, 8, 5, 3, 1, 1),
    ('74000000-0000-4000-8000-000000000003', '72000000-0000-4000-8000-00000000000a', 1, 'collection_update', 23.08, 8, 5, 3, 1, 1),
    ('74000000-0000-4000-8000-000000000004', '72000000-0000-4000-8000-00000000000a', 0, 'analytics_page', 25.42, 8, 5, 3, 1, 1),
    -- Single-snapshot, unpriced, and empty users.
    ('74000000-0000-4000-8000-000000000011', '72000000-0000-4000-8000-00000000000b', 0, 'collection_create', 5.92, 2, 2, 2, 0, 0),
    ('74000000-0000-4000-8000-000000000021', '72000000-0000-4000-8000-00000000000c', 0, 'collection_create', 0, 2, 2, 0, 0, 2),
    ('74000000-0000-4000-8000-000000000031', '72000000-0000-4000-8000-00000000000d', 0, 'analytics_page', 0, 0, 0, 0, 0, 0)
) AS snapshot (id, user_id, days_ago, capture_source, total_value_usd, total_copies, unique_cards, priced_groups, missing_finish_groups, missing_price_groups)
CROSS JOIN LATERAL (
    SELECT (timezone('utc', now()))::date - snapshot.days_ago AS snapshot_date,
           CASE WHEN snapshot.days_ago = 0
                THEN timezone('utc', now())
                ELSE ((timezone('utc', now()))::date - snapshot.days_ago) + TIME '12:00'
           END AS stamped_at
) AS dated;

-- Positions are stamped like their snapshot. A priced position's estimate is its unit price times
-- its copy count (every group is near mint).
INSERT INTO public.collection_value_snapshot_positions (id, snapshot_id, position_key, game, name, set_code, collector_number, catalog_print_id, finish, condition, notes, copy_count, valuation_status, unit_price_usd, estimated_value_usd, inserted_at)
SELECT pos.id::uuid, pos.snapshot_id::uuid, pos.position_key, pos.game, pos.name, pos.set_code,
       pos.collector_number, pos.catalog_print_id::uuid, pos.finish, 'near_mint', NULL, pos.copy_count,
       pos.valuation_status, pos.unit_price_usd, pos.unit_price_usd * pos.copy_count, snapshot.inserted_at
FROM (VALUES
    -- History user, 9 days ago: the foil Bolt and Pikachu.
    ('75000000-0000-4000-8000-000000000101', '74000000-0000-4000-8000-000000000001', 'dfd91261cd015e4129ac29143ff082308353fc0256d4302045ebd2180cc21ef6', 'mtg', 'Lightning Bolt', 'TLE', '32', '6881d7c8-5bb7-4f8c-9f03-50fb1309d9c8', 'foil', 1, 'priced', 8.00),
    ('75000000-0000-4000-8000-000000000102', '74000000-0000-4000-8000-000000000001', '0c46d8394bbd08c3b0f813b127c5cccc3f192595a1823114acacc23fe5297894', 'pokemon', 'Pikachu', 'BS', '58', NULL, 'nonfoil', 1, 'missing_price', NULL),
    -- History user, 2 days ago.
    ('75000000-0000-4000-8000-000000000201', '74000000-0000-4000-8000-000000000002', 'dfd91261cd015e4129ac29143ff082308353fc0256d4302045ebd2180cc21ef6', 'mtg', 'Lightning Bolt', 'TLE', '32', '6881d7c8-5bb7-4f8c-9f03-50fb1309d9c8', 'foil', 1, 'priced', 9.00),
    ('75000000-0000-4000-8000-000000000202', '74000000-0000-4000-8000-000000000002', 'a6679b0e491a66da80320d96bb6bbde6dfd330e61b149704b00db6acb6a56790', 'mtg', 'Lightning Bolt', 'TLE', '32', '6881d7c8-5bb7-4f8c-9f03-50fb1309d9c8', 'nonfoil', 2, 'priced', 5.20),
    ('75000000-0000-4000-8000-000000000203', '74000000-0000-4000-8000-000000000002', 'd50ce2b7fbdd8e06714d55da83e8c8a128e7eb3f4d68cfe20a158c167af872fb', 'mtg', 'Wastes', 'FIN', '309', 'c61feafd-ef09-437c-a12c-fd7d6cb8c15a', 'nonfoil', 3, 'priced', 0.70),
    ('75000000-0000-4000-8000-000000000204', '74000000-0000-4000-8000-000000000002', 'b2f2b1329b70e4568e8ded4e4697555bbcf10c785cb9cf1e568bed8ccf99b786', 'mtg', 'Fire // Ice', 'MH2', '290', '0e09b054-4d33-4a12-bf2a-9b0009f33044', 'unknown', 1, 'missing_finish', NULL),
    ('75000000-0000-4000-8000-000000000205', '74000000-0000-4000-8000-000000000002', '0c46d8394bbd08c3b0f813b127c5cccc3f192595a1823114acacc23fe5297894', 'pokemon', 'Pikachu', 'BS', '58', NULL, 'nonfoil', 1, 'missing_price', NULL),
    -- History user, yesterday.
    ('75000000-0000-4000-8000-000000000301', '74000000-0000-4000-8000-000000000003', 'dfd91261cd015e4129ac29143ff082308353fc0256d4302045ebd2180cc21ef6', 'mtg', 'Lightning Bolt', 'TLE', '32', '6881d7c8-5bb7-4f8c-9f03-50fb1309d9c8', 'foil', 1, 'priced', 10.00),
    ('75000000-0000-4000-8000-000000000302', '74000000-0000-4000-8000-000000000003', 'a6679b0e491a66da80320d96bb6bbde6dfd330e61b149704b00db6acb6a56790', 'mtg', 'Lightning Bolt', 'TLE', '32', '6881d7c8-5bb7-4f8c-9f03-50fb1309d9c8', 'nonfoil', 2, 'priced', 5.19),
    ('75000000-0000-4000-8000-000000000303', '74000000-0000-4000-8000-000000000003', 'd50ce2b7fbdd8e06714d55da83e8c8a128e7eb3f4d68cfe20a158c167af872fb', 'mtg', 'Wastes', 'FIN', '309', 'c61feafd-ef09-437c-a12c-fd7d6cb8c15a', 'nonfoil', 3, 'priced', 0.90),
    ('75000000-0000-4000-8000-000000000304', '74000000-0000-4000-8000-000000000003', 'b2f2b1329b70e4568e8ded4e4697555bbcf10c785cb9cf1e568bed8ccf99b786', 'mtg', 'Fire // Ice', 'MH2', '290', '0e09b054-4d33-4a12-bf2a-9b0009f33044', 'unknown', 1, 'missing_finish', NULL),
    ('75000000-0000-4000-8000-000000000305', '74000000-0000-4000-8000-000000000003', '0c46d8394bbd08c3b0f813b127c5cccc3f192595a1823114acacc23fe5297894', 'pokemon', 'Pikachu', 'BS', '58', NULL, 'nonfoil', 1, 'missing_price', NULL),
    -- History user, today, at the catalog fixture's prices.
    ('75000000-0000-4000-8000-000000000401', '74000000-0000-4000-8000-000000000004', 'dfd91261cd015e4129ac29143ff082308353fc0256d4302045ebd2180cc21ef6', 'mtg', 'Lightning Bolt', 'TLE', '32', '6881d7c8-5bb7-4f8c-9f03-50fb1309d9c8', 'foil', 1, 'priced', 12.85),
    ('75000000-0000-4000-8000-000000000402', '74000000-0000-4000-8000-000000000004', 'a6679b0e491a66da80320d96bb6bbde6dfd330e61b149704b00db6acb6a56790', 'mtg', 'Lightning Bolt', 'TLE', '32', '6881d7c8-5bb7-4f8c-9f03-50fb1309d9c8', 'nonfoil', 2, 'priced', 5.19),
    ('75000000-0000-4000-8000-000000000403', '74000000-0000-4000-8000-000000000004', 'd50ce2b7fbdd8e06714d55da83e8c8a128e7eb3f4d68cfe20a158c167af872fb', 'mtg', 'Wastes', 'FIN', '309', 'c61feafd-ef09-437c-a12c-fd7d6cb8c15a', 'nonfoil', 3, 'priced', 0.73),
    ('75000000-0000-4000-8000-000000000404', '74000000-0000-4000-8000-000000000004', 'b2f2b1329b70e4568e8ded4e4697555bbcf10c785cb9cf1e568bed8ccf99b786', 'mtg', 'Fire // Ice', 'MH2', '290', '0e09b054-4d33-4a12-bf2a-9b0009f33044', 'unknown', 1, 'missing_finish', NULL),
    ('75000000-0000-4000-8000-000000000405', '74000000-0000-4000-8000-000000000004', '0c46d8394bbd08c3b0f813b127c5cccc3f192595a1823114acacc23fe5297894', 'pokemon', 'Pikachu', 'BS', '58', NULL, 'nonfoil', 1, 'missing_price', NULL),
    -- Single-snapshot user, today.
    ('75000000-0000-4000-8000-000000001101', '74000000-0000-4000-8000-000000000011', 'a6679b0e491a66da80320d96bb6bbde6dfd330e61b149704b00db6acb6a56790', 'mtg', 'Lightning Bolt', 'TLE', '32', '6881d7c8-5bb7-4f8c-9f03-50fb1309d9c8', 'nonfoil', 1, 'priced', 5.19),
    ('75000000-0000-4000-8000-000000001102', '74000000-0000-4000-8000-000000000011', 'd50ce2b7fbdd8e06714d55da83e8c8a128e7eb3f4d68cfe20a158c167af872fb', 'mtg', 'Wastes', 'FIN', '309', 'c61feafd-ef09-437c-a12c-fd7d6cb8c15a', 'nonfoil', 1, 'priced', 0.73),
    -- Unpriced user, today.
    ('75000000-0000-4000-8000-000000002101', '74000000-0000-4000-8000-000000000021', '0c46d8394bbd08c3b0f813b127c5cccc3f192595a1823114acacc23fe5297894', 'pokemon', 'Pikachu', 'BS', '58', NULL, 'nonfoil', 1, 'missing_price', NULL),
    ('75000000-0000-4000-8000-000000002102', '74000000-0000-4000-8000-000000000021', '59ef1eaada35bae9f0883c28b940c0bb7bf75afdaaa152820057435982be941d', 'pokemon', 'Charizard', 'BS', '4', NULL, 'nonfoil', 1, 'missing_price', NULL)
) AS pos (id, snapshot_id, position_key, game, name, set_code, collector_number, catalog_print_id, finish, copy_count, valuation_status, unit_price_usd)
JOIN public.collection_value_snapshots AS snapshot ON snapshot.id = pos.snapshot_id::uuid;

-- Product events in their stored shape: snake_case metadata keys, normalized context values.
INSERT INTO public.product_events (id, user_id, event_name, surface, device_class, acquisition_context, value_intent, metadata, inserted_at)
SELECT product_event.id::uuid, product_event.user_id::uuid, product_event.event_name, product_event.surface, product_event.device_class, product_event.acquisition_context,
       product_event.value_intent, product_event.metadata::jsonb,
       CASE WHEN product_event.days_ago = 0
            THEN timezone('utc', now())
            ELSE ((timezone('utc', now()))::date - product_event.days_ago) + product_event.at_time
       END
FROM (VALUES
    -- Inside the seven-day window.
    ('76000000-0000-4000-8000-000000000001', '72000000-0000-4000-8000-00000000000a', 'value_surface_engaged', 'collection_index', 'desktop', NULL, 'collection_overview', '{}', 0, TIME '00:00'),
    ('76000000-0000-4000-8000-000000000002', '72000000-0000-4000-8000-00000000000a', 'value_surface_engaged', 'collection_index', 'desktop', NULL, 'highest_value_sort', '{"sort": "value_desc"}', 0, TIME '00:00'),
    ('76000000-0000-4000-8000-000000000003', '72000000-0000-4000-8000-00000000000a', 'collection_add_context_selected', 'catalog_index', 'mobile', 'pack', NULL, '{"from": "catalog_index"}', 1, TIME '12:00'),
    ('76000000-0000-4000-8000-000000000004', '72000000-0000-4000-8000-00000000000a', 'pack_set_selected', 'catalog_index', 'tablet', 'pack', NULL, '{"set_code": "FIN"}', 1, TIME '12:01'),
    ('76000000-0000-4000-8000-000000000005', '72000000-0000-4000-8000-00000000000b', 'value_surface_engaged', 'collection_index', 'tablet', NULL, 'collection_overview', '{}', 3, TIME '12:00'),
    -- Older than the window.
    ('76000000-0000-4000-8000-000000000006', '72000000-0000-4000-8000-00000000000a', 'collection_card_created', 'card_form', 'desktop', 'manual', NULL, '{"card_id": "73000000-0000-4000-8000-000000000008", "catalog_print_id": null, "quantity": 1, "save_mode": "save"}', 9, TIME '12:00'),
    ('76000000-0000-4000-8000-000000000007', '72000000-0000-4000-8000-00000000000a', 'value_surface_engaged', 'card_show', 'unknown', NULL, 'card_detail', '{"card_id": "73000000-0000-4000-8000-000000000001"}', 10, TIME '12:00')
) AS product_event (id, user_id, event_name, surface, device_class, acquisition_context, value_intent, metadata, days_ago, at_time);
