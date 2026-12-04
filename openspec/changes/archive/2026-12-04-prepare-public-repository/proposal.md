## Why

The owner plans to make the GitHub repository `jedibatman/grimoire` public, so its Actions minutes stop being metered. A read-only public-readiness sweep on 2026-12-04, checked by two independent reviewers, found no secrets, no personal data, and no Comprehensive Rules text. It left two items to settle first, and a few small ones:

- **Card data notice.** The committed catalog seed bundle under `src/catalog-seed/mtg` and several catalog test fixtures hold Scryfall card data, including Wizards of the Coast card text. The repository's MIT `LICENSE` reads as if it covered them, and nothing credits Scryfall or carries Wizards' Fan Content Policy notice. The owner chose on 2026-12-04 to keep the seed and add a notice.
- **Decision record 0006.** [Decision record 0006](../../../../docs/decisions/0006-local-rule-text-in-the-app.md) lets the app store Comprehensive Rules text in its own database. It says the repository is private and asks to be revisited before the repository becomes public. The owner reaffirmed it on 2026-12-04: going public changes nothing the app stores or shows, and rule text stays out of the repository.
- **Small items.** No `SECURITY.md` tells a reader how to report a vulnerability privately. The agents' worktree folder `.claude/worktrees/` is ignored only through one machine's `.git/info/exclude`.

**Status: plan review closed after two rounds and claimed 2026-12-04; built on `change/prepare-public-repository/1`. Merged into `main` and archived with spec sync 2026-12-04.**

## What Changes

- **README notice.** `README.md` gains a `Data And Trademarks` section. It says the MIT license covers Grimoire's own code and documentation only. It names the Scryfall data in the catalog seed bundle, the bundled symbology file, and the Scryfall-derived test fixtures, credits Scryfall, and says Grimoire is not produced by or endorsed by Scryfall. It also carries Wizards of the Coast's Fan Content Policy notice. `LICENSE` keeps the plain MIT text, so GitHub still detects the license (design Decision 1).
- **Decision record 0006 reassessed in place.** Its Context drops the claim that the repository is private and says the owner is making it public. A dated reassessment line records the owner's 2026-12-04 decision. The Reassessment Trigger drops the trigger that has now fired and keeps the other two. The Decision section does not change (design Decision 2).
- **Security policy.** A short root `SECURITY.md` says how to report a vulnerability privately through GitHub, and that only `main` is supported (design Decision 3).
- **Authority map.** The README's documentation table gains owners for third-party data and trademarks, and for vulnerability reporting (design Decision 4).
- **Ignore rule.** `.gitignore` ignores `/.claude/worktrees/` (design Decision 5).

No code, route, schema, CI, dependency, or data change. The seed bundle and fixtures stay as they are.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `current-state-documentation`: gains "Third-Party Data Notice And Security Policy" (`README.md` carries the data and trademark notice, and `SECURITY.md` gives the private reporting route), and "Explicit Documentation Authorities" names the owners of those two kinds of information.

## Impact

- **Documentation:** `README.md`, `SECURITY.md` (new), and `docs/decisions/0006-local-rule-text-in-the-app.md`.
- **Repository configuration:** `.gitignore`.
- **Not in scope:**
  - The GitHub settings the sweep recommends: fork-PR workflow approval, allowed actions, secret scanning and push protection, private vulnerability reporting, a `main` ruleset, and artifact retention. Each needs the owner's approval as a GitHub write at the visibility switch, and several unlock only once the repository is public.
  - The visibility switch itself.
  - Any history rewrite.
  - The private-runner wording in `track-and-shorten-validation`'s design, which that change owns.
- **Coordination:** no path overlaps `fix-linux-ci-test-failures` or `track-and-shorten-validation`, the two changes `building`.
- **Unchanged:** `LICENSE`, the catalog seed bundle, every test fixture, and the `grimoire-app` project.
