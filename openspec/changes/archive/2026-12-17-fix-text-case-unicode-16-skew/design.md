## Context

`TextCaseContractTests.Check` compares the committed table with the host's mappings. A scalar both sides map must match exactly; a scalar only one side maps is tolerated at or above U+0250 (`ToleratedFrom`), or when it is U+017F's upper case (`LongS`, which every ICU host maps to `S` and invariant mode does not). Anything else fails.

The table holds `upper U+019B → U+A7DC` and `lower U+A7DC → U+019B`, both added in Unicode 16, which the .NET 11 runtime's invariant data carries. `ubuntu-24.04` loads an ICU from before Unicode 16, so the host maps neither. The lower entry is at U+A7DC, above U+0250, and is tolerated; the upper entry is at U+019B and fails. The failing run (49824035160) listed exactly one failure, so U+019B is the only one-sided entry below U+0250 on that host.

## Goals / Non-Goals

**Goals:** CI's table test passes on `ubuntu-24.04` while still failing any other one-sided entry below U+0250.

**Non-Goals:** rewriting the table, changing the tolerance floor, or tolerating by a mapping's target. A broader rule (for example, tolerating any one-sided entry whose mapping lands at or above U+0250) would also cover a future Unicode addition, but it widens what the test lets through for every Latin letter; the named exception matches the existing U+017F pattern and the one case seen.

## Decisions

### Decision 1: Name U+019B's upper case as a second exception

`Check` tolerates a one-sided `upper` entry for U+019B only when the file maps it and the host does not, through a named constant with a comment saying why (Unicode 16's U+A7DC, absent from older ICU). The skew runs only that way: a host that upper-cases U+019B while the table does not would disagree with production's own data, so it still fails. The lower table gets no exception at U+019B: no host lower-cases it.

### Decision 2: Prove it on any host

A new test builds the host table without U+019B's upper entry (`HostTable.Value.Without(upper: 0x019B)`) and the file from that reduced table with the entry added back (U+A7DC, simple U+A7DC), so the two differ only there on a Mac, CI, or invariant mode. It requires no failures and a single tolerated `("upper", 0x019B)`; before the fix it fails with `upper U+019B: only the file maps it`, the CI message. A second test does the reverse, built as `host = HostTable.Value.With(upper: (0x019B, new([0xA7DC], 0xA7DC)))` and `file = host.Without(upper: 0x019B)`, and requires `upper U+019B: only the host maps it`; it guards the direction and passes before the fix too.

## Risks / Trade-offs

- [Nothing compares the table with invariant mode on CI] → The test tolerates one-sided entries at or above U+0250, so when a future SDK's invariant data gains case pairs there, CI's table check stays green while the table drifts from production. A CI step that runs this class with `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true` and `--no-build` would compare it exactly; that is deferred, outside this fix.
- [A later SDK's Unicode data adds another case partner below U+0250] → The test fails on CI again with the code point named, and the fix is the same one-line exception or a rethink of the rule then.
- [A host whose ICU maps U+019B differently from the file] → Still fails: the exception covers only a one-sided entry.

## Evidence

| Run | Result |
| --- | --- |
| `TextCaseContractTests` with the new tests, before the fix, macOS ICU (12/17/2026) | 15 of 16 passed; `ATableOnlyU019BUpperEntryPassesOnAnOlderIcuHost` failed, as CI's check did |
| Same class after the fix at 4ecc2018, macOS ICU and `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true` (12/17/2026) | 16 of 16 passed on each |
| `pnpm validate` at 4ecc2018 (12/17/2026) | Passed, every lane: `Grimoire.Server.Tests` 461 passed, `Grimoire.Server.IntegrationTests` 5,173 passed, `Grimoire.GameRules.Tests` 1,710 passed, 0 failed; frontend e2e, `test:scripts`, the four EF pending-model checks, the image build, and the Compose gates passed. `pnpm check:naming` no hits; `pnpm check:write-set` 3 paths inside the declared set |
| CI `Validate` on `main` at be02e523, run 50156168309 (12/17/2026) | Passed, every job: Backend (including the EF pending-model check that had not run on `main` since 12/14/2026), Frontend, OpenSpec governance and docs, Image and Compose, five integration shards, and four release browser shards |

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan 1 (12/17/2026) | Independent general-purpose subagent | 1: the carried-over "A newer host ICU" scenario contradicted the new exception, and its U+A7CB example was false (the table maps U+A7CB). Minor: the exception tolerated both directions; no invariant-mode CI check was weighed; the cause commit was misnamed; the skipped EF step could fail separately | Scenario rewritten (U+A7CE, "apart from U+019B's upper case"); exception made file-only with a reverse test; invariant-mode CI check named as deferred; proposal names 48bdeab4; U+A7CB comment fix and EF note added to tasks |
| Plan 2 (12/17/2026) | Same reviewer | None. Minor: spell out the reverse test's construction; it passes before the fix; a repeated phrase in the scenario; a stray blank line | All four applied. No further material findings |
| Implementation (12/17/2026) | Fresh general-purpose subagent, tier T1, over `770d7f67..4ecc2018` | None. Minor: task 2.2's "the class passes" had no recorded evidence yet; task 1.3 was ticked in the fix commit; an ambiguous "which Unicode 16 added" in the iOS guide | Evidence recorded; 1.3's tick left as is (accurate); the guide sentence reworded. No further material findings |
