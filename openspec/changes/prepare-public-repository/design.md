## Context

The owner will switch `jedibatman/grimoire` from private to public so its Actions minutes are free. A read-only sweep on 2026-12-04 covered the current tree, all history, PRs, Actions logs and artifacts, and the repository settings. Two independent reviewers checked it: one tested every claim, and one swept blind from a mirror clone of exactly what GitHub holds. Neither found a credential to rotate, any personal data, or any Comprehensive Rules text. Both named the same top item: the third-party card data has no notice.

The owner decided two things on 2026-12-04:

- **Seed bundle:** keep it, and add a notice. The rejected options were slimming future seeds, which would change what card detail shows because the app reads `flavor_text`, `purchase_uris`, and `prices`, and removing the seed and purging history, which would need a new repository because GitHub keeps pull-request refs.
- **Decision record 0006:** reaffirm it.

## Goals / Non-Goals

**Goals**

- A reader of the public repository can see what the MIT license covers, where the card data comes from, and Wizards of the Coast's Fan Content Policy notice.
- Decision record 0006 is true for a public repository, and records why it still holds.
- A security reporter has a private route.
- The agents' worktree folder cannot be committed from a fresh clone.

**Non-Goals**

- Any GitHub setting or the visibility switch. Those are owner-approved GitHub writes done at the switch, and several unlock only once the repository is public.
- Changing the seed bundle, the fixtures, `LICENSE`, or the history.
- Verifying Scryfall's current terms. The sweep could not read Scryfall's pages automatically, so the owner reads them by hand before the switch. The notice states only facts the repository already shows.

## Decisions

### 1. The notice lives in the README; `LICENSE` stays plain MIT

GitHub detects the license from an unmodified `LICENSE` file, and an extra paragraph there can break detection. The README is what a visitor reads first. So `README.md` gains a `## Data And Trademarks` section, placed before `## Known Gaps`, and `LICENSE` is untouched. The section says:

- The MIT license in `LICENSE` covers Grimoire's own code and documentation.
- Scryfall data: the card, set, and symbol files in `src/catalog-seed/mtg` (not Grimoire's own `rules_support_manifest.jsonl`), the bundled symbology file `src/backend/Grimoire.Server/Features/Catalog/Internal/Symbology/symbology.v1.json`, and the Scryfall-derived test fixtures, such as those under `tests/Fixtures/catalog` and `tests/Fixtures/decks`, come from [Scryfall](https://scryfall.com). They are not covered by the MIT license. Grimoire is not produced by or endorsed by Scryfall.
- Card names, card text, mana symbols, and other Magic: The Gathering content belong to Wizards of the Coast.
- Wizards of the Coast's standard Fan Content Policy notice, verbatim: "Grimoire is unofficial Fan Content permitted under the Fan Content Policy. Not approved/endorsed by Wizards. Portions of the materials used are property of Wizards of the Coast. ©Wizards of the Coast LLC." It links the policy at `https://company.wizards.com/en/legal/fancontentpolicy`, the URL decision record 0002 already cites. No agent fetches it.

*Alternative rejected:* a separate `NOTICE` file. It is one more file for a reader to find, and the README is already the documentation authority map's entry point.

### 2. Decision record 0006 is updated in place, not superseded

The decision text, "Grimoire may store the Comprehensive Rules text in its own database and show it to the app's signed-in users", and every bullet under it are unchanged. Going public changes the Context, which said "Its Git repository is private", and fires one Reassessment Trigger. Under "Decision Records With Current State", wording and current-state updates are in-place edits, and only a reversed or replaced decision needs a new record. So:

- **Context:** "Its Git repository is private." becomes "The owner is making its Git repository public, and the repository holds no rule text." That wording is true both before and after the switch, so the change can land while the repository is still private.
- **Metadata:** a dated line: `- Reassessed: 2026-12-04, before the repository is made public; the owner reaffirmed the decision.` `check:docs` reads only `Status`, `Current state`, and `Superseded by`, and ignores other keys, as it already does for `Current since`.
- **Consequences:** one bullet recording the reassessment and its reasoning. The rule text lives only in the app's database and the owner's Git-ignored files, so publishing the repository publishes none of it. The app's audience and terms do not change.
- **Reassessment Trigger:** drops "the repository becomes public" and keeps "the app is opened to the public, or the app is monetized in any way".

*Alternative rejected:* a new record 0007 superseding 0006 with the same decision. It would duplicate an unchanged decision, which the index's rules reserve for reversals.

### 3. `SECURITY.md` points at GitHub private vulnerability reporting

A short root file, `# Security Policy`, with a TL;DR at the top:

- Only the latest `main` is supported.
- Report a vulnerability privately through the repository's Security tab ("Report a vulnerability"), not in a public issue.
- Grimoire is a personal project: reports are read when the owner can, with no response-time promise.

It names no email address. Private vulnerability reporting is a setting the owner turns on at the switch, which the switch checklist lists, so the file's route works once the repository is public. It is a root file, not a guide under `docs/`, so `docs/README.md` does not list it.

### 4. The authority map gains two owners

"Explicit Documentation Authorities" says a new kind of documentation gets its owner in the README's authority map in the same change. Two new kinds arrive here, so the table gains two rows and the requirement's list of owners gains both (a MODIFIED delta):

- **Third-party data sources and trademarks:** the README's `Data And Trademarks` section.
- **Vulnerability reporting:** `SECURITY.md`.

### 5. `.gitignore` names the worktree folder only

The rule is `/.claude/worktrees/`, not `/.claude/`, so a future committed `.claude/settings.json` or shared agent configuration is not silently ignored. The entry sits next to the other local-tool entries with a one-line comment.

## Risks / Trade-offs

- **The Scryfall terms are unverified.** If they bar redistributing bulk data, the notice does not cure that, and the owner would need the rejected purge option. Mitigation: the owner reads Scryfall's terms before the switch. The switch checklist in the sweep report says so.
- **The notice wording is a statement, not legal advice.** It repeats Wizards' published notice and states where the data comes from. It makes no claim about what license Scryfall grants.

## Global Constraints

- No absolute local paths. No owner email address. No Comprehensive Rules text.
- `pnpm run check:docs` passes. Every repository path the new text names exists, and decision record 0006 keeps valid metadata and allowed link targets only (main specs, archived changes, other records, the index, and `https:` links).
- `pnpm check:naming` passes.

## Interfaces

None. This is a documentation and configuration change.

## Review Focus

- The notice states only facts the repository supports, and the Fan Content Policy notice is verbatim.
- Decision record 0006 edits stay editorial: the decision text is unchanged.
- `SECURITY.md` is not a current document, so `check:docs` does not scan it. The evidence records a `git grep` showing it has no email address and no absolute path.
- `check:docs` rules for decision records and README paths.

## Evidence

Run on `change/prepare-public-repository/1` on 2026-12-04, with `SECURITY.md` staged:

- `pnpm run check:docs`: passed. The new README paths resolve, and decision record 0006 keeps valid metadata and link targets.
- `pnpm run check:openspec` and `pnpm exec openspec validate prepare-public-repository --strict`: passed.
- `pnpm check:naming`: no hits.
- `pnpm check:write-set`: every changed path is inside the declared set.
- `git diff --check`: clean.
- `git check-ignore -v .claude/worktrees/x`: matched by `.gitignore:13:/.claude/worktrees/`.
- `git grep -nE '@|/U[s]ers/|/h[o]me/' SECURITY.md`: no match, so no email address or home path.

No stack ran: the change touches documentation and `.gitignore` only, so `pnpm validate` has nothing to exercise.

## Plan Review Evidence

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| 1 (2026-12-04) | Independent general-purpose agent | 3: the notice missed `deck-catalog.supplement.sql` and `symbology.v1.json`; the spec said the data, not Grimoire, is not produced by Scryfall; the authority map needed rows for the two new kinds of documentation | Data list widened (Decision 1, spec, task 2.1); wording fixed to "Grimoire is not produced by or endorsed by Scryfall" throughout; Decision 4 and a MODIFIED delta for "Explicit Documentation Authorities" added. Minors taken: timing-neutral 0006 wording, a `git grep` of `SECURITY.md` in the evidence, staging `SECURITY.md` before `check:docs` |
| 2 (2026-12-04) | Same reviewer, delta only | None. All three round-1 findings confirmed fixed; the MODIFIED delta diffed as a faithful copy plus the two owners and one scenario | Minor taken: the README text names the two fixture folders explicitly. No further material findings |

## Implementation Review

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| 1 (2026-12-04) | Independent general-purpose agent, tier T1 single layered pass over `d9769ffe` | None. It re-ran every evidence check, confirmed every named path is tracked and holds Scryfall data, that no other Scryfall fixture was missed, that 0006's Decision section is byte-identical to `main`, and that the commit is unsigned | Minors: `SECURITY.md` says "owner" as Decision 3 does. Accepted as they are: the seed manifest file counts among the "card, set, and symbol files", which errs toward caution, and `SECURITY.md`'s route needs private vulnerability reporting turned on at the switch, which the merge handoff names. No further material findings |
