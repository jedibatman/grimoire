# Catalog Source Roadmap

Grimoire keeps Scryfall as the active Magic: The Gathering source while the
product is still validating market fit. The current goal is to avoid future
source lock-in without paying the migration cost too early.

## Current stance

- Scryfall remains the active MTG metadata and image source for bootstrap,
  sync, and local browsing.
- No direct Gatherer ingestion work is planned in the current phase.
- New catalog features should prefer normalized domain fields over downstream
  dependence on raw Scryfall payload shape.

## Roadmap

### Phase 1: Keep Scryfall, stop deepening the dependency

- Continue using Scryfall for current bootstrap, sync, and image support.
- Avoid new product features that hardcode Scryfall-specific concepts into core
  domain logic unless there is no reasonable alternative.
- Prefer normalized card and print fields when adding new metadata.

### Phase 2: Introduce provider boundaries

- Split ingestion into explicit provider roles:
  - metadata provider
  - valuation provider
  - imagery provider
- Keep Scryfall as the only concrete implementation at first, but treat it as
  one provider rather than the platform itself.
- Add source metadata to imports and imported records so Grimoire can track the
  upstream provider, dataset version, and external identifiers that produced
  the local record.
- Keep catalog readiness independent from imagery so the product can still work
  if image sourcing changes later.

### Phase 3: Prepare the non-Scryfall replacement path

- Make MTGJSON the default replacement target for card and print metadata if
  commercialization becomes real.
- Treat valuation and pricing as a separate provider concern from metadata,
  since the product value is collection analytics and aggregate value rather
  than card browsing alone.
- Treat images as supplemental rather than core to product readiness.

### Phase 4: Commercialization trigger

Begin the migration away from Scryfall only when one of these becomes true:

- Grimoire shows strong market fit and a real monetization plan.
- Scryfall usage becomes a concrete business blocker.
- Legal review says continuing with Scryfall is incompatible with the planned
  paid model.

At that point:

- move metadata to MTGJSON or another commercially acceptable source
- decide image strategy separately
- only pursue Gatherer ingestion if Wizards permission and licensing are
  secured in writing

### Phase 5: Optional official-source track

- Keep Gatherer as a future research track rather than the default roadmap.
- Revisit a Gatherer adapter only if official access becomes strategically
  important and written permission exists for automated access and any needed
  image usage.

## Implementation principles

- Keep browser and API behavior source-agnostic wherever practical.
- Preserve current Scryfall commands and workflows during the transition.
- Make missing images a supported state.
- Ensure valuation and analytics can operate without image presence.

## Why this roadmap

- Scryfall is practical for the current pre-market-fit stage.
- MTGJSON is the leading candidate for a paid-product metadata path.
- Gatherer is technically interesting but remains legally risky enough that it
  should stay permission-gated unless commercialization justifies the work.
