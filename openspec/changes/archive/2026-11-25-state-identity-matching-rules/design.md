## Context

Two rules live in code and tests but not in the `identity-and-access` main spec.

**bcrypt cost range.** `AccountPasswordVerifier.Classify` accepts a bcrypt hash only if it matches `^\$2[aby]\$(0[4-9]|1[0-4])\$[./A-Za-z0-9]{53}$`, so its cost is `04` through `14` (`MaxBcryptCost = 14`). Anything else is `StoredHashKind.Unusable`, which runs exactly one dummy V3 verification and fails. The cap exists because bcrypt's work doubles per cost step: a stored cost of 31 would stall a sign-in request indefinitely. The floor is bcrypt's own minimum. Phoenix stored cost 12. Tests: `AccountPasswordVerifierTests.BcryptCostsAboveTheCapAreUnusable` (4, 12, 14 usable; 15, 31 not) and `UnusableHashesRunExactlyOneDummyVerificationAndFail` (`$2b$03$…`, `$2b$15$…`, `$2a$31$…`).

**Provider slug match.** `external_identities` is unique on `(issuer, subject)` and also stores `provider`, the configured slug. In `ExternalIdentityService`:

- sign-in (`SignInAsync`) finds the row by issuer and subject and returns `provider_mismatch` (sign-in failed page) when its provider differs from the callback's slug; it then re-reads the row by issuer, subject, provider, and owner under the user lock;
- link (`LinkAsync`) finds the row the same way and returns `provider_mismatch` (link failed page);
- approval consumption returns `provider_mismatch` (identity unavailable, link unconsumed); an approval whose provider is no longer configured is invalid before that.

Settings list each linked identity with `LabelOf(provider) ?? provider`, so an identity whose slug is no longer configured shows its slug and can still be unlinked; the unconfigured slug is not linkable. Tests: `AnIdentityStoredUnderAnotherProviderIsNeverUsedThroughThisOne` (sign-in, two links, and an approval through another slug sharing the authority) and `AnApprovalForARemovedProviderIsInvalid`.

## Goals / Non-Goals

**Goals:**

- State both rules normatively, with scenarios, in the requirements that own them.
- Say what renaming a provider slug does to existing links, and how an owner recovers.
- Test the rename path end to end, since no test covers it as one story.

**Non-Goals:**

- Changing either rule, the cost range, or reconciliation behavior.
- A slug migration command or automatic rewrite of stored slugs. Renaming a provider is rare in a personal app, and the unlink-and-relink path covers it. The docs do not offer a manual `UPDATE` of `external_identities.provider`: on `grimoire-app` that is a write to the owner's data and needs the owner's approval.

## Decisions

### 1. Where each rule goes

- The cost range extends the existing bcrypt sentence of "Password Compatibility Boundary", and the failure sentence names it as a generic failure. A new scenario, "Refuse a bcrypt cost outside the verified range", pins the dummy verification and unchanged hash.
- The slug rule extends "External Identity Reconciliation Without Email Auto-Merge", because that requirement defines how an identity is recognized. The first sentence ("identify an external identity by the provider issuer and subject pair … globally unique") stays: the pair is still the identity and still unique; the slug is a constraint on which provider may use it. The sentence "A recognized issuer-and-subject pair SHALL sign in its existing internal owner" and the scenario "Sign in an existing linked identity" are qualified with "through the provider it was stored under" and "under the callback's provider", so they no longer overlap the new refusal. Two scenarios are added: "Refuse an identity stored under another provider" and "Recover links after a provider slug is renamed".

### 2. What the spec says about a renamed slug

The spec states the observable consequences, all of which follow from code that exists today:

- the old link can neither sign in nor be linked again through the renamed slug (`provider_mismatch`);
- an outstanding approval naming the old slug is invalid (the provider is not configured);
- settings list the link under its stored slug, and the owner can unlink it under the usual last-sign-in-method rule;
- after the unlink, linking the same upstream account through the new slug works;
- the application never rewrites stored slugs.

Most owners are not locked out. An externally provisioned or approved account is confirmed, and a magic link signs in, and confirms, any passwordless account, so the owner can sign in another way and unlink. One edge case remains: an unconfirmed account with a stored password and no other identity, which only link intent from a legacy account, or identity rows copied in from the earlier database, can produce. Its magic link is refused as mixed state, the browser offers no password form, and the last-sign-in-method rule blocks the unlink, so it needs the owner's own database fix. This is accepted: the owner's data is not expected to hold such an account, and a rename is rare. The rename scenario's WHEN names the accounts it covers (confirmed, or with another identity).

### 3. Test

Add `RenamingAProviderSlugStrandsItsLinksUntilUnlinked` to `AccountExternalSignInPostgreSqlTests`, using the existing `StartAsync(..., reset: false)` pattern from `AnApprovalForARemovedProviderIsInvalid`:

1. a host with provider `alpha` provisions and links a user;
2. a second host on the same database configures the same issuer as `beta` only;
3. a fresh browser's sign-in through `beta` fails, with no new user or link;
4. the owner signs in by magic link; settings list the identity with provider and label `alpha`, and `beta` is linkable;
5. linking through `beta` fails with `link-failed`;
6. the owner unlinks the `alpha` identity, then linking through `beta` succeeds and the row's provider is `beta`.

After steps 3 and 5, the test also asserts that the `alpha` row keeps its id, provider, and `last_used_at`, and that the step 3 browser has no session.

### 4. Ownership, slices, and archive

One contributor (this session) owns the delta, the test file, and the two docs. Commits: the approved plan; the test, docs, evidence, and task state; then, after validation and review, the archive move and the main-spec sync together. Archive is normal spec sync.

## Risks / Trade-offs

- **[Spec states a limitation as a rule]** The stranded-link behavior could read as a feature. → It is stated as a consequence of the slug rule, with a recovery path, and the non-goal records that a migration command is not wanted now.

## Migration Plan

None.

## Open Decisions

None.

## Plan Review Evidence

### Round 1 (2026-11-25)

Independent reviewer (general-purpose subagent, read-only). The deltas differ from the main spec only by the additions, every new claim was traced to code, and the planned test is feasible with the existing helpers. Findings, all incorporated:

- **Material:** the unchanged sentence "A recognized issuer-and-subject pair SHALL sign in its existing internal owner" and the scenario "Sign in an existing linked identity" contradicted the new refusal for a cross-slug callback → both are qualified by the provider (Decision 1).
- **Material:** the design's no-lockout rationale held for provisioned and approved accounts but not for an unconfirmed, password-holding account linked by link intent (magic link refused as mixed state, unlink blocked) → Decision 2 states the real reason and accepts the edge case, and the rename scenario's WHEN names the accounts it covers.
- Minor: `docs/development/development.md` did not already state the slug match → the proposal and task 2.2 now add it there.
- Minor: the manual `UPDATE` recovery path would be a write to the owner's data → the docs do not offer it, and the non-goal says why.
- Minor: no test asserted that a refused cross-slug callback leaves the stored row untouched → the new test asserts id, provider, `last_used_at`, and no session.
- Minor: the spec explained only the cost cap → it now also names `04` as bcrypt's minimum.

### Round 2 (2026-11-25)

Same reviewer. No material findings: M1 and M2 are resolved with no new contradiction, and both MODIFIED requirements still differ from the main spec only by the intended changes. Minor wording findings, incorporated:

- the rename scenario's relink could still end `provider_already_linked` when the account already links another identity through the renamed slug → the THEN names that exception;
- the edge-case sentence overstated its sources and claimed an unrecorded fact about the owner's data → it names rows copied from the earlier database and says such an account is not expected;
- "Approve an external identity attachment" could read as covering a pair held under another slug → its WHEN now says "under the approval's provider".

Plan review closed at Round 2 with no further material feedback.

## Implementation Review Evidence

### Round 1 (2026-11-25)

Independent reviewer (general-purpose subagent, read-only). No material findings: the test covers Decision 3's six steps, every assertion can fail (the shared `ShiftedTimeProvider` freezes the second host's clock, so an unwanted `Touch` would move `last_used_at`; the `alpha` label assertion proves the settings fallback to the stored slug, since the helper configures "alpha label"; the `1416` count of 2 is scoped to this test's collector), both doc additions match `ExternalIdentityService` and `AccountSettingsEndpoints`, and every rule in the delta has a test. Minor findings:

- `docs/development/development.md` promised the unlink-and-relink without the spec's exceptions → it now says "usually" and names the `provider_already_linked` case (fixed);
- the cross-slug approval path does not assert the stored row's `last_used_at` → accepted: the code returns before `Touch`, and the approval path already asserts no link and an unconsumed token;
- the row-capture query relies on there being one row → accepted: the final total-count assertion catches any extra row.

Implementation review closed at Round 1 with no material findings.

## Verification Evidence

### Targeted Run (2026-11-25, task 2.1)

`RenamingAProviderSlugStrandsItsLinksUntilUnlinked`, `AnIdentityStoredUnderAnotherProviderIsNeverUsedThroughThisOne`, `AnApprovalForARemovedProviderIsInvalid`, and `UnlinkFollowsTheBaselineLastMethodGuard` passed, 4 tests.

### Whole Gate (2026-11-25, task 3.1)

`pnpm validate` passed in 9m40s: Grimoire.Server.IntegrationTests 4244 passed (one more than before this change), Grimoire.Server.Tests 437 passed, Grimoire.GameRules.Tests 808 passed, none failed; Playwright e2e, script tests, the image build, the stack verify (29/29), and the restart gates (31/31) passed. `pnpm check:naming`, `check:openspec`, and `check:docs` pass. The review fix after it changed one sentence of `docs/development/development.md`, and `check:docs` passes after it.
