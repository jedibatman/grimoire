# Decision Index

This folder holds Grimoire's decision records. A record explains a costly choice: the context, the decision, and what follows from it. It is rationale, not a requirement. Behavior is defined by the main specs under `openspec/specs/`, and a record links the specs that encode its decision.

## Record Format

Each record is a file named `NNNN-kebab-title.md`, numbered in order and never renumbered. It starts with a `# NNNN. Title` heading, then a metadata list:

- `Status`: `Accepted` or `Superseded`.
- `Current state`: `Current`, `Not current`, or `Superseded`.
- `Date`: the acceptance date, or, when none was recorded, the date the decision was first committed, marked as such. Later current-state changes add a dated line.
- `Superseded by`: a link to the successor record, only when superseded.
- `Related`: links to main spec requirements and archived OpenSpec changes.

The body has `## Context`, `## Decision`, and `## Consequences` sections. A record that is not current adds `## Becomes Current When`, which names the change that makes it current and what must happen first. A record may add other sections its decision needs, such as `## Reassessment Trigger`.

## Status And Current State

The two fields answer different questions, so acceptance never claims that something is running.

- `Status` says whether the decision is accepted.
- `Current state` says whether the application implements it today. An accepted decision whose work has not landed stays `Not current` until it does.

## Changing A Record

- Reversing or replacing a decision takes a new record that supersedes the old one. The old record's `Status` and `Current state` become `Superseded`, it links its successor under `Superseded by`, and the new record links back.
- Updating the current state, links, or wording is an in-place edit. A current-state change adds a dated line.

## What Records Hold

Records hold rationale only: no tasks, status ledgers, or requirements. Requirements belong in main specs, and active work belongs in OpenSpec changes.

Among repository files, a record links only main specs (`openspec/specs/`), archived OpenSpec changes (`openspec/changes/archive/`), other records, and this index. It never links an active change, so archiving a change cannot break a record. It may name a future change in plain text. In-file heading links and external `https:` links are fine.

## Records

| Record | Title | Status | Current State |
| --- | --- | --- | --- |
| [0001](0001-scryfall-current-catalog-source.md) | Scryfall as the current catalog source | Accepted | Current |
| [0002](0002-rules-provenance-without-verbatim-text.md) | Rules provenance without verbatim text | Superseded | Superseded |
| [0003](0003-vue-frontend.md) | Vue 3 frontend | Accepted | Current |
| [0004](0004-dotnet-feature-first-modular-monolith.md) | .NET 11 feature-first modular monolith | Accepted | Current |
| [0005](0005-rules-engine-architecture-direction.md) | Rules engine architecture direction | Accepted | Not current |
| [0006](0006-local-rule-text-in-the-app.md) | Local rule text in the app | Accepted | Current |
| [0007](0007-frontend-design-system.md) | Frontend design system | Accepted | Current |
| [0008](0008-interface-copy-conventions.md) | Interface copy conventions | Accepted | Not current |
| [0009](0009-native-ios-app.md) | Native iOS app | Accepted | Not current |
