-- Commander banlist fixture, data only, for deck shape manifest v1.
--
-- Rows for the two banlist tables (src/backend/Grimoire.Server/Features/Decks/Internal/Persistence/DeckShape.v1.json),
-- loaded into a database that `migrate` has already given the deck shape and that holds the catalog
-- read fixture (tests/Fixtures/catalog/catalog.v1.data.sql), whose Oracle cards the resolved entries
-- reference. Each harness loads it as the migration role, because the web role may only read these
-- tables. It creates, alters, and drops nothing, and holds no psql meta-commands, roles, or grants.
--
-- Five Commander snapshots, so the latest completed one is a real choice:
--   b1...01  completed, effective 2026-04-17, ingested 2026-04-18: the latest completed snapshot;
--   b1...02  completed, effective 2026-01-01, ingested later (2026-06-01): an older effective date loses;
--   b1...03  completed, undated, ingested latest (2026-07-01): a dated snapshot wins over an undated one;
--   b1...04  failed, effective 2026-09-01: never chosen;
--   b1...05  started, effective 2026-10-01: never chosen.
-- The latest snapshot's six entries cover every resolution status and the conditional and category
-- restrictions, and are inserted out of normalized-name order.

INSERT INTO public.mtg_banlist_snapshots (
    id, format, source_kind, source_uri, source_version, source_sha256, effective_date, status,
    entry_count, unresolved_entry_count, error_summary, ingested_at, inserted_at, updated_at)
VALUES
    ('b1000000-0000-4000-8000-000000000001', 'commander', 'url', 'https://example.test/commander-banlist',
     '2026-04-17', '1111111111111111111111111111111111111111111111111111111111111111', '2026-04-17', 'completed',
     6, 3, NULL, '2026-04-18 10:00:00', '2026-04-18 10:00:00', '2026-04-18 10:00:00'),
    ('b1000000-0000-4000-8000-000000000002', 'commander', 'file', 'fixtures/commander-banlist-2026-01.txt',
     '2026-01-01', '2222222222222222222222222222222222222222222222222222222222222222', '2026-01-01', 'completed',
     1, 0, NULL, '2026-06-01 09:00:00', '2026-06-01 09:00:00', '2026-06-01 09:00:00'),
    ('b1000000-0000-4000-8000-000000000003', 'commander', 'manual', 'manual',
     'undated', '3333333333333333333333333333333333333333333333333333333333333333', NULL, 'completed',
     1, 1, NULL, '2026-07-01 08:00:00', '2026-07-01 08:00:00', '2026-07-01 08:00:00'),
    ('b1000000-0000-4000-8000-000000000004', 'commander', 'url', 'https://example.test/commander-banlist',
     '2026-09-01', '4444444444444444444444444444444444444444444444444444444444444444', '2026-09-01', 'failed',
     0, 0, 'The source could not be read.', '2026-09-02 07:00:00', '2026-09-02 07:00:00', '2026-09-02 07:00:00'),
    ('b1000000-0000-4000-8000-000000000005', 'commander', 'url', 'https://example.test/commander-banlist',
     '2026-10-01', '5555555555555555555555555555555555555555555555555555555555555555', '2026-10-01', 'started',
     0, 0, NULL, '2026-10-02 07:00:00', '2026-10-02 07:00:00', '2026-10-02 07:00:00');

INSERT INTO public.mtg_banlist_entries (
    id, banlist_snapshot_id, format, source_name, normalized_name, restriction_kind, condition_text, category,
    oracle_card_id, resolution_status, resolution_notes, inserted_at, updated_at)
VALUES
    -- The latest completed snapshot.
    ('b2000000-0000-4000-8000-000000000001', 'b1000000-0000-4000-8000-000000000001', 'commander',
     'Missing Relic', 'missing relic', 'banned', NULL, NULL,
     NULL, 'unresolved', 'No local Oracle card matched.', '2026-04-18 10:00:00', '2026-04-18 10:00:00'),
    ('b2000000-0000-4000-8000-000000000002', 'b1000000-0000-4000-8000-000000000001', 'commander',
     'Emrakul, the Aeons Torn', 'emrakul, the aeons torn', 'banned', NULL, NULL,
     '900ca697-ad38-4b2b-bc74-2ff7eb6ea951', 'resolved', NULL, '2026-04-18 10:00:00', '2026-04-18 10:00:00'),
    ('b2000000-0000-4000-8000-000000000003', 'b1000000-0000-4000-8000-000000000001', 'commander',
     'Lutri, the Spellchaser', 'lutri, the spellchaser', 'companion_only', 'Banned as companion.', NULL,
     NULL, 'unresolved', 'No local Oracle card matched.', '2026-04-18 10:00:00', '2026-04-18 10:00:00'),
    ('b2000000-0000-4000-8000-000000000004', 'b1000000-0000-4000-8000-000000000001', 'commander',
     'Conspiracy cards', 'conspiracy cards', 'category', NULL, 'conspiracy',
     NULL, 'category', 'Category entry does not resolve to one card.', '2026-04-18 10:00:00', '2026-04-18 10:00:00'),
    ('b2000000-0000-4000-8000-000000000005', 'b1000000-0000-4000-8000-000000000001', 'commander',
     '  Black   Lotus ', 'black lotus', 'banned', NULL, NULL,
     '5089ec1a-f881-4d55-af14-5d996171203b', 'resolved', NULL, '2026-04-18 10:00:00', '2026-04-18 10:00:00'),
    ('b2000000-0000-4000-8000-000000000006', 'b1000000-0000-4000-8000-000000000001', 'commander',
     'Alpha Card', 'alpha card', 'banned', NULL, NULL,
     NULL, 'ambiguous', 'Multiple local Oracle cards matched.', '2026-04-18 10:00:00', '2026-04-18 10:00:00'),

    -- The older dated snapshot.
    ('b2000000-0000-4000-8000-000000000007', 'b1000000-0000-4000-8000-000000000002', 'commander',
     'Sol Ring', 'sol ring', 'banned', NULL, NULL,
     '6ad8011d-3471-4369-9d68-b264cc027487', 'resolved', NULL, '2026-06-01 09:00:00', '2026-06-01 09:00:00'),

    -- The undated snapshot.
    ('b2000000-0000-4000-8000-000000000008', 'b1000000-0000-4000-8000-000000000003', 'commander',
     'Undated Relic', 'undated relic', 'banned', NULL, NULL,
     NULL, 'unresolved', 'No local Oracle card matched.', '2026-07-01 08:00:00', '2026-07-01 08:00:00');
