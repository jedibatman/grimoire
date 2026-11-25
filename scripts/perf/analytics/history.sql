-- The dashboard owner's history: :history_days earlier daily snapshots, each a copy of the
-- owner's latest snapshot (the current day's, which the app captured) with every priced value
-- moved by a fixed pseudo-random factor between -20% and +20%, so movers, losers, and
-- concentration have work to do. Header counts are copied from the latest snapshot and each
-- total is the sum of its positions. perf.mjs runs it on the grimoire-validate database only
-- while the owner has exactly one snapshot. `:'owner'` is replaced by the owner's id as a quoted
-- literal and :history_days by a positive integer. One transaction, so a failure leaves no
-- header without its positions and total.
BEGIN;

WITH latest AS (
  SELECT id, snapshot_date, total_copies, unique_cards, priced_groups, missing_finish_groups, missing_price_groups
  FROM collection_value_snapshots
  WHERE user_id = :'owner'::uuid
  ORDER BY snapshot_date DESC
  LIMIT 1
),
headers AS (
  INSERT INTO collection_value_snapshots (id, snapshot_date, capture_source, total_value_usd, total_copies, unique_cards,
                                          priced_groups, missing_finish_groups, missing_price_groups, user_id,
                                          inserted_at, updated_at)
  SELECT gen_random_uuid(),
         latest.snapshot_date - days.d,
         'collection_update',
         0,
         latest.total_copies,
         latest.unique_cards,
         latest.priced_groups,
         latest.missing_finish_groups,
         latest.missing_price_groups,
         :'owner'::uuid,
         (latest.snapshot_date - days.d)::timestamp + time '12:00',
         (latest.snapshot_date - days.d)::timestamp + time '12:00'
  FROM latest
  CROSS JOIN generate_series(1, :history_days) AS days (d)
  RETURNING id, snapshot_date
)
INSERT INTO collection_value_snapshot_positions (id, position_key, game, name, set_code, collector_number, catalog_print_id,
                                                 finish, condition, notes, copy_count, valuation_status, unit_price_usd,
                                                 estimated_value_usd, snapshot_id, inserted_at)
SELECT gen_random_uuid(),
       p.position_key,
       p.game,
       p.name,
       p.set_code,
       p.collector_number,
       p.catalog_print_id,
       p.finish,
       p.condition,
       p.notes,
       p.copy_count,
       p.valuation_status,
       round(p.unit_price_usd * moved.factor, 2),
       round(p.estimated_value_usd * moved.factor, 2),
       h.id,
       h.snapshot_date::timestamp + time '12:00'
FROM headers AS h
CROSS JOIN latest
JOIN collection_value_snapshot_positions AS p ON p.snapshot_id = latest.id
CROSS JOIN LATERAL (
  SELECT 1 + ((abs(hashtext(p.position_key || ':' || h.snapshot_date::text)::bigint) % 41) - 20) / 100.0 AS factor
) AS moved;

UPDATE collection_value_snapshots AS s
SET total_value_usd = totals.total
FROM (
  SELECT p.snapshot_id, coalesce(sum(p.estimated_value_usd), 0) AS total
  FROM collection_value_snapshot_positions AS p
  JOIN collection_value_snapshots AS owned ON owned.id = p.snapshot_id
  WHERE owned.user_id = :'owner'::uuid
  GROUP BY p.snapshot_id
) AS totals
WHERE s.id = totals.snapshot_id
  AND s.user_id = :'owner'::uuid
  AND s.snapshot_date < (SELECT max(snapshot_date) FROM collection_value_snapshots WHERE user_id = :'owner'::uuid);

COMMIT;
