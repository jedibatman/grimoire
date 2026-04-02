# Recognition Smoke Fixtures

This directory holds the first deterministic local fixture corpus for the self-hosted
recognition work.

## Current shape

The `smoke` dataset is intentionally small and conservative. It exists to prove
that the Elixir evaluation harness can load local image files, submit them through
`Grimoire.Recognition`, and compare the observed runtime envelope against a stable
baseline.

Until a real recognition pipeline lands, the Rust runtime shell returns a
structured `no_match` envelope with `failure_reason: pipeline_not_implemented`
for valid images. These fixtures therefore act as harness-regression assets, not
quality claims about exact-card recognition.

## Layout

- `manifest.json` — dataset definition and expected baseline outcomes
- `smoke/*.png` — local deterministic image inputs used by `mix recognition.eval`

## Verification

Run:

```bash
mix recognition.eval --dataset smoke
```

The report should list each fixture, the observed result, and whether it matched
the baseline in `manifest.json`.
