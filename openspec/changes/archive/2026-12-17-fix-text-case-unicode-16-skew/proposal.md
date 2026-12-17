## Why

CI's `Validate` run on `main` has failed since the first run that included the shared case table (added in 48bdeab4, first run at 26b9b330 on 12/16/2026): `TextCaseContractTests.TheCommittedTableMatchesThisHost` reports `upper U+019B: only the file maps it` on `ubuntu-24.04`. The shared case table, `src/contracts/text/case-v1.json`, is written in .NET's invariant globalization mode, whose case data is Unicode 16. Unicode 16 gave U+019B (`ƛ`) an upper case, U+A7DC. The runner's ICU predates Unicode 16, so it leaves U+019B alone. The test tolerates a scalar that only one side maps at or above U+0250, and below it only U+017F's upper case, so U+019B fails it. A Mac's newer ICU maps U+019B, so the failure never showed locally.

The table is right: production runs in invariant mode and maps U+019B as the file does. The tolerance rule is too narrow for a host whose ICU is older than the runtime's Unicode data.

**Status: drafted 12/17/2026; the Repository Owner asked for this fix as a small OpenSpec change on 12/17/2026.**

## What Changes

- **Tolerance.** The table test also tolerates U+019B's upper case when only the table maps it (the skew runs one way, as U+017F's runs the other). Every other one-sided scalar below U+0250, and a host-only U+019B upper case, still fails.
- **Test.** New cases in `TextCaseContractTests` simulate a host without U+019B's upper case (passes, tolerated) and a table without it (fails); the existing "another one-sided entry below U+0250 fails" case keeps guarding the rule. The U+A7CB case's comment, which says the table lacks U+A7CB, is corrected: the table maps it.
- **Docs.** The host-skew bullet in the iOS development guide and the test class's summary name U+019B.

No production code, table, generated Swift, CI, or dependency changes.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `ios-application`: "Web Text Case Table For The Phone" tolerates U+019B's upper case.

## Impact

- **Tests:** `tests/Grimoire.Server.Tests/Contracts/TextCaseContractTests.cs`.
- **Docs:** `docs/development/ios.md` (shared with `add-ios-collection-portability` and `add-ios-card-scanning`, both planned; this change edits only the host-skew bullet).
- **Unchanged:** `src/contracts/text/case-v1.json`, the generated Swift table, the web's casing, and the `grimoire-app` project.
