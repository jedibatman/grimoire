-- The capture owner's extra groups: :extension_groups one-copy groups added to the collection
-- performance fixture (../collection/fixture.sql), so the owner holds the capture size. Up to
-- half are catalog-backed on priced nonfoil prints the owner does not hold yet, so the captured
-- positions carry values; the rest are manual. perf.mjs runs it on the grimoire-validate
-- database. `:'owner'` is replaced by the owner's id as a quoted literal and :extension_groups
-- by a positive integer.
WITH priced AS (
  SELECT p.id, p.name, p.set_code, p.collector_number, row_number() OVER (ORDER BY p.id DESC) AS g
  FROM catalog_prints AS p
  WHERE p.game = 'mtg'
    AND p.provider = 'scryfall'
    AND p.price_usd IS NOT NULL
    AND p.is_nonfoil_available
    AND NOT EXISTS (SELECT 1 FROM cards AS held WHERE held.user_id = :'owner'::uuid AND held.catalog_print_id = p.id)
  ORDER BY p.id DESC
  LIMIT :extension_groups / 2
),
groups AS (
  SELECT g, 'mtg'::text AS game, name::text, set_code::text, collector_number::text, id AS print_id
  FROM priced
  UNION ALL
  SELECT (SELECT count(*) FROM priced) + s,
         (ARRAY['pokemon', 'lorcana', 'yugioh', 'other'])[1 + s % 4],
         'Analytics perf card ' || lpad(s::text, 4, '0'),
         'APS' || (s % 7),
         (1 + s % 300)::text,
         NULL::uuid
  FROM generate_series(1, :extension_groups - (SELECT count(*) FROM priced)::integer) AS s
)
INSERT INTO cards (id, game, name, set_code, collector_number, quantity, finish, condition, notes,
                   user_id, catalog_print_id, inserted_at, updated_at)
SELECT gen_random_uuid(),
       game,
       name,
       set_code,
       collector_number,
       1,
       'nonfoil',
       'near_mint',
       'analytics perf',
       :'owner'::uuid,
       print_id,
       timestamp '2026-02-01 00:00:00' + make_interval(secs => g::double precision),
       timestamp '2026-02-01 00:00:00' + make_interval(secs => g::double precision)
FROM groups;
