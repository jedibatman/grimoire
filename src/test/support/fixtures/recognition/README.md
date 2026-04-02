# Recognition Smoke Fixtures

This directory holds the deterministic local corpus for the exact-card recognition
slice.

## Current shape

S01 used two identical 1x1 PNG placeholders so the Elixir harness could exercise
its request/response plumbing. T01 replaces that placeholder corpus with committed
local PNGs built from the seeded card metadata in
`src/test/support/fixtures/files/default_cards_fixture.json`.

The smoke dataset is now intentionally future-looking:

- `clear-lightning-bolt` should become a confident exact match for Lightning Bolt.
- `clear-lightning-strike` should become a confident exact match for Lightning Strike.
- `glare-lightning-bolt` should stay an honest `no_match/low_confidence` case.

Until the Rust scorer lands later in S02, the runtime still returns the placeholder
`pipeline_not_implemented` envelope, so `mix recognition.eval --dataset smoke` is
expected to fail against these new expectations for now.

## Layout

- `manifest.json` — smoke dataset definitions and expected outcomes
- `smoke/*.png` — committed local upload fixtures used by `mix recognition.eval`
- `../../../native/recognizer/assets/reference/manifest.json` — runtime-owned local
  reference corpus keyed by oracle id and name

## Verification

Use the focused fixture guardrail now:

```bash
mix test src/test/grimoire/recognition_fixture_test.exs
```

Once the exact-card scorer lands later in the slice, the end-to-end smoke report
should pass with:

```bash
mix recognition.eval --dataset smoke
```
