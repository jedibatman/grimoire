# 0001. Scryfall as the Current Catalog Source

- Status: Accepted
- Current state: Current
- Date: 2026-03-31 (first recorded in the repository; no acceptance date was recorded)
- Related: [Scryfall-Current Normalized Source Boundary](../../openspec/specs/catalog-management/spec.md#requirement-scryfall-current-normalized-source-boundary), [Provider Provenance And Image-Independent Product Readiness](../../openspec/specs/catalog-management/spec.md#requirement-provider-provenance-and-image-independent-product-readiness)

## Context

Grimoire needs Magic: The Gathering card, print, set, price, and image data. It is a personal project that is still validating market fit. Changing catalog sources is expensive, but so is building on one source so deeply that it can never be replaced. The goal is to avoid future source lock-in without paying the migration cost too early.

Scryfall is practical at this stage. MTGJSON is the leading candidate if Grimoire ever becomes a paid product. Gatherer, the official Wizards of the Coast database, is technically interesting but legally risky without permission.

## Decision

Scryfall is the only active Magic: The Gathering source for metadata and images, for bootstrap, sync, and local browsing. Grimoire does not ingest Gatherer data.

While Scryfall stays the source, Grimoire limits how deeply it depends on it:

- New catalog features prefer normalized card and print fields over Scryfall's raw payload shape, and avoid building Scryfall-specific concepts into core domain logic unless there is no reasonable alternative.
- Browser and API behavior stays source-agnostic wherever practical.
- Current Scryfall commands and workflows are preserved during any later transition.
- A missing image is a supported state, and valuation and analytics work without images.

## Consequences

- The catalog stores one Oracle concept per Scryfall `oracle_id`, one print per Scryfall card identifier, and one set per normalized set code. Consumers use those normalized identities and fields, as the [source boundary requirement](../../openspec/specs/catalog-management/spec.md#requirement-scryfall-current-normalized-source-boundary) defines.
- Imported records keep their game, provider, external identifiers, provider URI, and raw provider payload. Image URIs are optional presentation data, so catalog readiness, search, and detail never depend on images. The [provenance requirement](../../openspec/specs/catalog-management/spec.md#requirement-provider-provenance-and-image-independent-product-readiness) defines this.
- The direction of travel is to split ingestion into separate metadata, valuation, and imagery provider roles, with Scryfall as one provider among them rather than the platform itself. That split is **not implemented**. Today's provider fields and image fallbacks are not separate provider roles, and multi-provider, MTGJSON, and Gatherer ingestion do not exist.
- This record is Current because Phoenix implements the decision, and the synced, stack-neutral catalog specs that encode it also bind the target.

## Reassessment Trigger

Grimoire moves away from Scryfall only when one of these becomes true:

- Grimoire shows strong market fit and has a real monetization plan.
- Scryfall usage becomes a concrete business blocker.
- Legal review finds that continuing with Scryfall is incompatible with a planned paid model.

If that happens:

- Card and print metadata moves to MTGJSON or another commercially acceptable source. MTGJSON is the leading candidate.
- Valuation and pricing are treated as a separate provider concern from metadata, because the product's value is collection analytics and aggregate value, not card browsing alone.
- Image strategy is decided separately, and images stay supplemental to product readiness.
- Gatherer ingestion is pursued only if Wizards of the Coast grants permission and licensing in writing, for automated access and any image use. Until then Gatherer stays a research idea, not a plan.
