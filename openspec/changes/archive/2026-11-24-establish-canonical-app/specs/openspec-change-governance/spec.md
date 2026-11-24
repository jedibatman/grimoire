## RENAMED Requirements

- FROM: `### Requirement: Exact deletion-only legacy freeze`
- TO: `### Requirement: Exact deletion-only retired planning freeze`

## MODIFIED Requirements

### Requirement: Exact deletion-only retired planning freeze
The governance checker SHALL permanently encode the following canonical retired planning path/hash pairs, SHALL require any temporary manifest to be semantically identical to this set, and SHALL use the same set after manifest deletion:

| SHA-256 | Repository-relative path |
| --- | --- |
| `7d41d111da35bffe1e9486def7f6841c907e04e837576b14ecb7dafeb92f5df9` | `.artifacts/browser/2026-04-02T14-27-26-618Z-session/t03-browser-timeline.json` |
| `18db5e1368a0fbc83269c381f8c3880fd408e3703617e942438416abc6cb9308` | `docs/catalog-source-roadmap.md` |
| `9e0a2958fdaa28da23915425d3bac5cd0a8ea5b8f21ff5cf0aea1545da41c570` | `docs/planning/commander-capability-coverage/owner-plan.md` |
| `c17eb99d775d894d32614bd621cbd55cff8515b1ef9db199f95cc3d2cb996dc0` | `docs/planning/commander-capability-coverage/selected-deck-baseline-2026-06-03.md` |
| `683888132db426d175722393e7bb05c151d6bea2fc9004b3a176b87c3cf5f50f` | `docs/planning/deck-import-bulk-edit/owner-plan.md` |
| `dd75a230d3e7938ae8618031c5a85bdf3e979a7140714cb4cdbb3c30411904f5` | `docs/planning/deck-playtester/owner-plan.md` |
| `1d64bd01b52d7c62c8a29b06b948ec7158cee21105be62f670805ceee5847104` | `docs/planning/full-scryfall-catalog/owner-plan.md` |
| `37e80774fc3c3b5e1a2184051a3bb5bd077e27fc82617926106c93cd5c0976e2` | `docs/planning/mtg-rules-engine/owner-plan.md` |

While the temporary retired planning manifest exists, it SHALL be a regular file checked without following symlinks, and the repository SHALL allow a canonical retired planning file to remain only at its canonical path with its canonical SHA-256 hash or to be deleted. Missing, extra, replaced, or changed manifest entries; additions; modifications; symlinks; noncanonical paths; and exact-content renames or copies among cached or nonignored untracked repository files SHALL fail. After the manifest is removed, every canonical path and the `docs/planning` root itself SHALL remain absent permanently, and matching retired planning content among cached or nonignored untracked Git candidates SHALL fail.

#### Scenario: A listed retired planning file is unchanged
- **WHEN** its path is present as a regular file and its SHA-256 matches the manifest
- **THEN** the freeze check passes that entry

#### Scenario: A listed retired planning file is deleted
- **WHEN** its manifest entry remains but the file no longer exists
- **THEN** the freeze check passes because deletion is permitted

#### Scenario: The manifest tries to redefine the baseline
- **WHEN** the manifest omits, adds, renames, or changes the hash of any canonical entry
- **THEN** the freeze check fails even if repository files were changed in the same commit

#### Scenario: Frozen retired planning content changes or moves
- **WHEN** a listed file changes, a new file or symlink appears under the frozen planning root, or an exact-hash copy appears at another cached or nonignored untracked path
- **THEN** the freeze check fails with repository-relative diagnostics

#### Scenario: Manifest path grammar is unsafe
- **WHEN** an entry uses an absolute, drive-letter, UNC, backslash, empty-segment, dot-segment, traversal, NUL, duplicate, or noncanonical path
- **THEN** parsing fails consistently on every supported platform

#### Scenario: Documentation curation removes the manifest
- **WHEN** the manifest is absent
- **THEN** governance uses the permanent compiled baseline and fails if any canonical path remains, matching content appears among cached or nonignored untracked Git candidates, or the planning root exists even as an empty directory or symlink

### Requirement: OpenSpec-only structured-work authority
The repository SHALL use bounded OpenSpec changes as the only authority for active scope, requirements, design, tasks, and task status; after normal sync, main OpenSpec specs SHALL be normative current capability authority. The retired planning files SHALL stay deleted and SHALL NOT be recreated, copied, or cited as authority.

#### Scenario: New structured work is proposed
- **WHEN** work needs active requirements, design, tasks, or status tracking
- **THEN** it is created in a bounded `openspec/changes/**` change rather than a bespoke owner plan or roadmap ledger

#### Scenario: Current implementation evidence conflicts with a synced capability
- **WHEN** code, tests, generated contracts, or runtime evidence disagrees with a main spec
- **THEN** the mismatch is treated as a defect, incomplete change, or explicit new OpenSpec proposal rather than settled by editing a current document or reviving retired planning prose
