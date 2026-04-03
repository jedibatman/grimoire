# Recognition Smoke Fixtures

This directory holds the deterministic local corpus for the exact-card recognition
slice.

## Current shape

S01 started with a thin three-fixture corpus that only proved two clear matches
and one generic no-match. T01 broadened the committed local dataset so the real
Phoenix ↔ Rust boundary now covers:

- `clear-lightning-bolt` — exact match for Lightning Bolt with
  `confidence >= 0.92`
- `clear-lightning-strike` — exact match for Lightning Strike with
  `confidence >= 0.92`
- `clear-delver-of-secrets` — exact match for Delver of Secrets with
  `confidence >= 0.92`
- `glare-lightning-bolt` — honest `no_match/degraded_quality` for a washed-out
  Bolt upload with `confidence <= 0.92`
- `ambiguous-lightning-bolt-strike` — honest `no_match/ambiguous_match` for a
  near-match blend that leaves the runner-up margin too small
- `cropped-lightning-bolt` — honest `no_match/framing_failure` when the upload
  no longer looks like a full card frame

`mix recognition.eval --dataset smoke` should pass once the local recognizer
binary is built. The smoke report now prints per-category coverage totals for
match, degraded, ambiguous, framing, runtime-failure, and malformed-fixture
checks. Runtime-failure and malformed-fixture rows are synthetic contract cases
layered alongside the real image corpus, so the CLI stays honest without
pretending timeout or invalid-response failures are image fixtures. Each report
line prints the observed status, oracle id, card name when present, confidence,
and expected contract so corpus regressions, scoring misses, and boundary
failures are distinguishable.

## Layout

- `manifest.json` — smoke dataset definitions and expected outcomes
- `smoke/*.png` — committed local upload fixtures used by `mix recognition.eval`
- `../../../native/recognizer/assets/reference/manifest.json` — runtime-owned local
  reference corpus keyed by oracle id and name

## Verification

Use the focused Elixir harness to lock report shape and malformed-fixture handling:

```bash
mix test src/test/grimoire/recognition_eval_test.exs
```

Run the end-to-end smoke corpus through the real boundary:

```bash
mix recognition.eval --dataset smoke
```

Use the health check as the quick runtime reachability signal after scorer changes:

```bash
mix run -e 'IO.inspect(Grimoire.Recognition.health())'
```

On a fresh worktree, build or test the native crate before relying on the smoke
report, because the default local command points at
`native/recognizer/target/debug/recognizer`.
