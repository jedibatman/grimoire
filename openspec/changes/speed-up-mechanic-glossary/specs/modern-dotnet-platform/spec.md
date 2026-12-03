## ADDED Requirements

### Requirement: Mechanic Glossary Resource Budget
With the app and database each limited to 2 CPUs and 2 GiB, the full catalog seed bootstrapped, a completed ruleset with text ingested, and a 1-minute load under 5 when the run starts, the glossary perf client under `scripts/perf/glossary/` SHALL measure the glossary operations and the glossary SHALL meet these budgets:

- **Warm reads.** On one signed-in session at concurrency 1, after 5 warm-up requests, in each of 3 repetitions of 20 requests: the list at or below 50 ms p95; a search, cycling fixed queries, at or below 50 ms p95; a detail cycling five fixed mechanics at or below 150 ms p95; and a detail of a different mechanic on every request, in list order, at or below 150 ms p95.
- **First read after a start.** In each of 3 rounds that restart the web container, wait until readiness reports the catalog `available`, and sign in: the first list at or below 5,000 ms, and in 3 further rounds the first detail at or below 5,000 ms.

The client SHALL refuse any Compose project but `grimoire-validate`, any origin but its own, and containers not limited as stated unless told to record an unlimited run; SHALL hold the validate-profile lock for its run; SHALL ingest nothing; and SHALL record per-repetition percentiles, errors, the load at start, the rules version, and the rules support snapshot build times. A missed budget MUST NOT be relaxed without the Repository Owner's decision.

#### Scenario: Measure the glossary budgets
- **WHEN** the glossary perf client runs under the stated limits
- **THEN** every warm p95 and every first-read round is within its budget, and the results are recorded as evidence

#### Scenario: Refuse an unprepared stack
- **WHEN** the client runs while no completed ruleset with text exists
- **THEN** it refuses before measuring and names the setup commands, and it ingests nothing
