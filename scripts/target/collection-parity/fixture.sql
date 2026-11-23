-- Synthetic performance owner (design Decision 13): 5,000 copies in 1,000 groups of five, a
-- third (333 groups) catalog-backed across distinct prints. perf.mjs runs it on the target
-- database and `reference.exs --explain` on the parity database, so both time the same rows.
-- `:'owner'` is replaced by the owner's id as a quoted literal. The owner must have no cards.
WITH prints AS (
  SELECT id,
         name,
         set_code,
         collector_number,
         CASE
           WHEN is_nonfoil_available THEN 'nonfoil'
           WHEN is_foil_available THEN 'foil'
           WHEN is_etched_available THEN 'etched'
           ELSE 'nonfoil'
         END AS finish,
         row_number() OVER (ORDER BY id) AS g
  FROM catalog_prints
  WHERE game = 'mtg' AND provider = 'scryfall'
  ORDER BY id
  LIMIT 333
),
groups AS (
  SELECT g, 'mtg'::text AS game, name::text, set_code::text, collector_number::text, id AS print_id, finish
  FROM prints
  UNION ALL
  SELECT 333 + s,
         (ARRAY['pokemon', 'lorcana', 'yugioh', 'other'])[1 + s % 4],
         'Synthetic card ' || lpad(s::text, 4, '0'),
         'SYN' || (s % 7),
         (1 + s % 300)::text,
         NULL::uuid,
         CASE WHEN s % 2 = 0 THEN 'nonfoil' ELSE 'foil' END
  FROM generate_series(1, 667) AS s
)
INSERT INTO cards (id, game, name, set_code, collector_number, quantity, finish, condition, notes,
                   user_id, catalog_print_id, inserted_at, updated_at)
SELECT gen_random_uuid(),
       game,
       name,
       set_code,
       collector_number,
       1,
       finish,
       (ARRAY['mint', 'near_mint', 'light_played', 'moderately_played', 'heavily_played', 'damaged'])[1 + g % 6],
       CASE WHEN g % 3 = 0 THEN NULL ELSE 'synthetic note ' || (g % 5) END,
       :'owner'::uuid,
       print_id,
       timestamp '2026-01-01 00:00:00' + make_interval(secs => (g * 5 + c)::double precision),
       timestamp '2026-01-01 00:00:00' + make_interval(secs => (g * 5 + c)::double precision)
FROM groups
CROSS JOIN generate_series(1, 5) AS c;
