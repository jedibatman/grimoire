-- What the playtest resource fixture needs from the grimoire-validate database, as one JSON
-- line. perf.mjs runs it read-only before it writes anything. `:commander_id` is replaced by
-- the synthetic commander's quoted identifier and `:banned_name_key` by the quoted, lowercased
-- name banlist.json bans.
--
--   islands             Oracle identifiers named exactly Island (the deck mainboard; exactly one)
--   commander           the synthetic commander row when an earlier run left it, else null
--   commanderReferences deck entries and commander designations that point at that row
--   bannedNameMatches   Oracle cards the banlist entry resolves to by lowercased name (exactly one)
--   completedRulesets   completed rulesets; none means rules.txt is ingested
--   completedBanlists   completed Commander banlist snapshots; none means banlist.json is ingested
SELECT jsonb_build_object(
  'islands', (SELECT coalesce(jsonb_agg(c.id ORDER BY c.id), '[]'::jsonb)
              FROM public.catalog_oracle_cards AS c
              WHERE c.game = 'mtg' AND c.provider = 'scryfall' AND c.name = 'Island'),
  'commander', (SELECT jsonb_build_object('id', c.id, 'name', c.name, 'typeLine', c.payload ->> 'type_line', 'printCount', c.print_count)
                FROM public.catalog_oracle_cards AS c
                WHERE c.id = :commander_id),
  'commanderReferences', (SELECT (SELECT count(*) FROM public.deck_entries WHERE oracle_card_id = :commander_id)
                                + (SELECT count(*) FROM public.deck_commanders WHERE oracle_card_id = :commander_id)),
  'bannedNameMatches', (SELECT count(*)
                        FROM public.catalog_oracle_cards AS c
                        WHERE c.game = 'mtg' AND c.provider = 'scryfall' AND lower(c.name) = :banned_name_key),
  'completedRulesets', (SELECT count(*) FROM public.mtg_rulesets WHERE status = 'completed'),
  'completedBanlists', (SELECT count(*) FROM public.mtg_banlist_snapshots WHERE format = 'commander' AND status = 'completed')
)::text;
