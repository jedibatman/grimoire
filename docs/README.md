# Documentation

TL;DR: six current guides describe Grimoire as it is today. Start with the architecture overview, use the development guide to run and validate the web app, the iOS development guide to build, test, and install the iPhone app, the parallel changes guide to build several changes at once, the operations guide to diagnose and recover the web app, and the design system guide to style and word the interface. Every current guide under `docs/` is listed here exactly once.

| Guide | Covers |
| --- | --- |
| [Architecture Overview](architecture.md) | How the app is built: features, persistence, routes, identity, jobs, the local topology, and the iPhone app |
| [Development](development/development.md) | Prerequisites, the two stack profiles, the native loop, catalog data, identity in development, and validation |
| [iOS Development](development/ios.md) | Prerequisites, the bundled catalog and its build phase, signing and installing on an iPhone, `pnpm ios:test`, user database migrations, the Usage Log and its report, backup export and import and ManaBox import, and the app's messages |
| [Parallel Changes](development/parallel-changes.md) | Write sets, claims, `change/<name>/<part>` branches, the branch check, the validate-profile lock, and generated-contract conflicts |
| [Operations](operations/operations.md) | Health and state diagnosis, diagnostics events, reset, backups and restore, credentials, and catalog and job commands |
| [Design System](design/design-system.md) | Design principles, visual direction, the foundation tokens, layout, component conventions, interaction rules, voice and copy, the iPhone mapping, and known gaps |

Accepted design rationale lives in the [decision records](decisions/decision-index.md). Normative behavior lives in the main specs under [`openspec/specs/`](../openspec/specs/), and the [README](../README.md#documentation) names the one owner of each kind of information.
