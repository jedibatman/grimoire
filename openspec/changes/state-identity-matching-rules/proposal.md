## Why

The final review of the migration (2026-11-25) found two identity rules the code enforces but the `identity-and-access` main spec does not state:

- `AccountPasswordVerifier` (`src/backend/Grimoire.Server/Features/Accounts/Internal/Access/AccountPasswords.cs`) verifies a bcrypt hash only when its cost is `04` through `14` (`MaxBcryptCost`), and treats any other cost as an unusable hash. The "Password Compatibility Boundary" requirement says only which prefixes are verified.
- `ExternalIdentityService` (`src/backend/Grimoire.Server/Features/Accounts/Internal/External/ExternalIdentityService.cs`) uses a stored issuer-and-subject pair only through the provider slug it was stored under: a sign-in, link, or approval through another slug ends `provider_mismatch`. The "External Identity Reconciliation Without Email Auto-Merge" requirement says identities are keyed by issuer and subject alone, and says nothing about what renaming a provider's slug does to existing links.

A spec that leaves out rules the code enforces cannot govern them, and the slug rule has an operational consequence an owner configuring providers needs to know.

## What Changes

- **Password Compatibility Boundary:** state the `04`–`14` cost range, why it exists, and that a hash outside it fails like any unknown-format hash after one dummy verification. Add a scenario for it.
- **External Identity Reconciliation Without Email Auto-Merge:** qualify the existing sign-in sentence and scenario so a known pair signs in only through the provider it was stored under, and state that a stored identity keeps its provider slug and is used only through it, and what renaming a slug does: old links are stranded, listed in settings under their old slug, unlinkable, and relinkable through the new slug after the unlink; outstanding approvals for the old slug are invalid; the app never rewrites stored slugs. Add scenarios for the cross-provider refusal and the rename recovery.
- **Tests:** the cost range and the cross-provider refusal are already tested. Add one integration test for the rename path: a stranded link, its listing under the old slug, its unlink, and the relink through the new slug.
- **Docs:** `docs/architecture.md` already states the cost range and the slug match; add the rename consequence there (External identities). `docs/development/development.md` (Configuring A Local Provider), where a slug is chosen, states neither; add the slug match and the rename consequence there.

No code behavior changes.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `identity-and-access`: "Password Compatibility Boundary" and "External Identity Reconciliation Without Email Auto-Merge" state rules the code already enforces.

## Impact

- **Tests:** `tests/Grimoire.Server.IntegrationTests/Accounts/AccountExternalSignInPostgreSqlTests.cs` gains one test.
- **Docs:** `docs/architecture.md`, `docs/development/development.md`.
- **Unchanged:** all application code, the database shape, routes, OpenAPI documents, and the frontend.
