-- What the playtest resource fixture needs from the grimoire-validate database, as one JSON
-- line. perf.mjs runs it read-only before it writes anything, and the run writes no catalog
-- row. `:commander_id` and `:commander_name` are replaced by the quoted Oracle identifier and
-- name of the seed commander, Caelorna, Coral Tyrant, and `:banned_name_key` by the quoted,
-- lowercased name banlist.json bans.
--
--   islands            Oracle identifiers named exactly Island (the deck mainboard; exactly one)
--   commanders         Oracle identifiers of the seed commander's row (the deck commander; exactly one)
--   bannedNameMatches  Oracle cards the banlist entry resolves to by lowercased name (exactly one)
--   completedRulesets  completed rulesets; none means rules.txt is ingested
--   completedBanlists  completed Commander banlist snapshots; none means banlist.json is ingested
SELECT jsonb_build_object(
  'islands', (SELECT coalesce(jsonb_agg(c.id ORDER BY c.id), '[]'::jsonb)
              FROM public.catalog_oracle_cards AS c
              WHERE c.game = 'mtg' AND c.provider = 'scryfall' AND c.name = 'Island'),
  'commanders', (SELECT coalesce(jsonb_agg(c.id ORDER BY c.id), '[]'::jsonb)
                 FROM public.catalog_oracle_cards AS c
                 WHERE c.game = 'mtg' AND c.provider = 'scryfall' AND c.id = :commander_id AND c.name = :commander_name),
  'bannedNameMatches', (SELECT count(*)
                        FROM public.catalog_oracle_cards AS c
                        WHERE c.game = 'mtg' AND c.provider = 'scryfall' AND lower(c.name) = :banned_name_key),
  'completedRulesets', (SELECT count(*) FROM public.mtg_rulesets WHERE status = 'completed'),
  'completedBanlists', (SELECT count(*) FROM public.mtg_banlist_snapshots WHERE format = 'commander' AND status = 'completed')
)::text;
