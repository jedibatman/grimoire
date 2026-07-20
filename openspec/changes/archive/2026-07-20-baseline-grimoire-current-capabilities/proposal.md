## Why

The platform migration needs a reviewed, stack-neutral statement of what Grimoire does today before Phoenix implementation details are replaced. Code, schema, generated contracts, tests, and reproducible local behavior currently provide that evidence, while the frozen planning corpus contains useful but sometimes stale or contradictory claims.

## What Changes

- Add eight current-capability specifications derived from verified implementation evidence.
- Record behavioral boundaries, authorization outcomes, durability, deterministic rules behavior, browser journeys, and public API contracts without prescribing Phoenix or the future .NET/Vue implementation.
- Preserve verified current limitations and explicit unsupported behavior instead of silently turning historical intent into migration scope.
- Add deterministic, non-secret evidence fixtures where generated output or normalized inventories are required to make the baseline reproducible.
- Resolve stale browser and generated-contract assertions by marking behavior normative only when it is supported by deterministic current-state evidence.
- Establish the synced capability specs as the normative parity boundary for later migration children.
- Make no application, database, route, credential, dependency, or durable local-runtime change. The sole runtime observation records the canonical PostgreSQL container's initial state, starts it only if needed, executes one fail-closed aggregate-only read transaction, and restores the initial stopped/running state.

## Capabilities

### New Capabilities

- `identity-and-access`: Canonical users, local and external sign-in/linking, account ceremonies, authorization, OAuth/OIDC provider behavior, and current token/session boundaries.
- `catalog-management`: Normalized catalog concepts and prints, search/detail behavior, provider provenance, reproducible seed/bootstrap, and catalog readiness.
- `collection-management`: Owner-scoped per-copy and grouped collection behavior, validation, valuation inputs, and mutation semantics.
- `analytics-and-operations`: Collection analytics, freshness and entitlement behavior, catalog/pricing operations, durable jobs, diagnostics, and recovery-visible state.
- `deck-management-and-import`: Deck ownership and construction, exact catalog resolution, preview/apply import modes, supported grammar, and explicit unsupported formats.
- `mtg-rules-capabilities`: Deterministic rules-kernel contracts, versioned provenance, typed capability providers, replay, viewer projection, coverage inventory, and explicit partial-conformance boundaries.
- `commander-playtesting`: Readiness-gated four-seat setup, deterministic snapshots, server-authoritative ephemeral sessions, AI/legal-action behavior, redaction, and authenticated browser journeys.
- `public-api`: The current versioned REST surface, authentication and scope rules, resource ownership, schemas, status/error outcomes, and the characterized PUT/PATCH compatibility seam.

### Modified Capabilities

None.

## Impact

This change affects only `openspec/changes/**`, non-secret evidence fixtures owned by this child, and—through normal OpenSpec archive sync—the eight new main specifications under `openspec/specs/**`. It does not change current Phoenix behavior or add target-stack implementation. Later signing, documentation, frontend-spike, platform-bootstrap, and vertical-slice changes depend on this reviewed baseline.
