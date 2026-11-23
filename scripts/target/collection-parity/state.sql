-- One owner's collection state for the differential (design Decision 13): every distinct row
-- shape with its copy count, ignoring ids and timestamps, plus each group's ids and
-- MIN(id::text) so the comparer can check a list's representative identifier.
-- Both sides run this exact text: reference.exs through Ecto on the parity database, and
-- run-target.mjs through `docker exec … psql` on the target database. `:'owner'` is replaced
-- by the owner's id as a quoted literal. Prints one JSON array.
SELECT coalesce(jsonb_agg(to_jsonb(g) ORDER BY g.min_id), '[]'::jsonb)::text
FROM (
  SELECT game,
         name,
         set_code,
         collector_number,
         catalog_print_id::text AS catalog_print_id,
         finish,
         condition,
         notes,
         quantity,
         count(*)::integer AS copies,
         min(id::text) AS min_id,
         jsonb_agg(id::text ORDER BY id::text) AS ids
  FROM cards
  WHERE user_id = :'owner'::uuid
  GROUP BY game, name, set_code, collector_number, catalog_print_id, finish, condition, notes, quantity
) AS g;
