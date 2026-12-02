# Documentation

TL;DR: four current guides describe the app as it is today. Start with the architecture overview, use the development guide to run and validate the app, the parallel changes guide to build several changes at once, and the operations guide to diagnose and recover it. Every current guide under `docs/` is listed here exactly once.

| Guide | Covers |
| --- | --- |
| [Architecture Overview](architecture.md) | How the app is built: features, persistence, routes, identity, jobs, and the local topology |
| [Development](development/development.md) | Prerequisites, the two stack profiles, the native loop, catalog data, identity in development, and validation |
| [Parallel Changes](development/parallel-changes.md) | Write sets, claims, `change/<name>/<part>` branches, the branch check, the validate-profile lock, and generated-contract conflicts |
| [Operations](operations/operations.md) | Health and state diagnosis, diagnostics events, reset, backups and restore, credentials, and catalog and job commands |

Accepted design rationale lives in the [decision records](decisions/decision-index.md). Normative behavior lives in the main specs under [`openspec/specs/`](../openspec/specs/), and the [README](../README.md#documentation) names the one owner of each kind of information.
