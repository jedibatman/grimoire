# Recognition Smoke Fixtures

This directory holds the deterministic local corpus for the exact-card recognition
slice.

## Current shape

S01 used two identical 1x1 PNG placeholders so the Elixir harness could exercise
its request/response plumbing. T01 replaced that placeholder corpus with committed
local PNGs built from the seeded card metadata in
`src/test/support/fixtures/files/default_cards_fixture.json`.

The smoke dataset now proves the real Phoenix ↔ Rust boundary across three honest
cases:

- `clear-lightning-bolt` must return `match` for Lightning Bolt with the seeded
  oracle id and `confidence >= 0.92`.
- `clear-lightning-strike` must return `match` for Lightning Strike with the
  seeded oracle id and `confidence >= 0.92`.
- `glare-lightning-bolt` must stay an honest `no_match/low_confidence` result
  for Lightning Bolt with `confidence <= 0.92`.

`mix recognition.eval --dataset smoke` should now pass once the local recognizer
binary is built. Each report line prints the observed status, oracle id, card
name, confidence, and expected contract so corpus regressions, scoring misses,
and boundary failures are distinguishable.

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
