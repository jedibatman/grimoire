// The Mac report over a usage log export (design, Decision 9, "Mac report", and Interfaces,
// "Usage Log Export"). The sample fixture is synthetic; the golden file is the one the Swift
// `EventLog.export(to:)` tests compare against, so the report reads the app's real format.
import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { after, describe, test } from "node:test";
import { fileURLToPath } from "node:url";

import { USAGE, formatText, parseExport, percentile, runEventsReport, summarize } from "./events-report.mjs";

const SCRIPT = fileURLToPath(new URL("./events-report.mjs", import.meta.url));
const SAMPLE = fileURLToPath(new URL("./fixtures/usage-events-sample.jsonl", import.meta.url));
const GOLDEN = fileURLToPath(
  new URL(
    "../../src/ios/Packages/GrimoireEvents/Tests/GrimoireEventsTests/Fixtures/usage-events-export.jsonl",
    import.meta.url,
  ),
);

const scratch = mkdtempSync(path.join(tmpdir(), "events-report-"));
after(() => rmSync(scratch, { recursive: true, force: true }));

let fileNumber = 0;
function writeScratch(text) {
  fileNumber += 1;
  const file = path.join(scratch, `export-${fileNumber}.jsonl`);
  writeFileSync(file, text);
  return file;
}

const HEADER = { app_version: "0.1.0 (1)", event_count: 0, exported_at: "2026-12-08T10:15:30Z", format: "grimoire-usage-events", version: 1 };
function event(overrides = {}) {
  return {
    app_version: "0.1.0 (1)",
    id: "0b6f5c1e-3f0a-4d6e-9a51-2c8f7e4d1a01",
    name: "app_opened",
    occurred_at: "2026-12-08T10:15:00.120Z",
    payload: { cold_start: true, new_session: true },
    schema_version: 1,
    session_id: "5d2c9a7e-8b14-4f63-a0e2-7c3b9f1d6e02",
    ...overrides,
  };
}
function exportText(events, header = {}) {
  const lines = [{ ...HEADER, event_count: events.length, ...header }, ...events].map((line) => JSON.stringify(line));
  return `${lines.join("\n")}\n`;
}

// Runs the report in process and captures its output.
function run(args) {
  const out = [];
  const errors = [];
  const code = runEventsReport(args, { write: (text) => out.push(text), report: (line) => errors.push(line) });
  return { code, stdout: out.join(""), stderr: errors.join("\n") };
}

const SAMPLE_REPORT = {
  date_range: { first: "2026-12-01T09:00:00.120Z", last: "2026-12-03T18:33:00.000Z" },
  event_count: 14,
  session_count: 3,
  events_by_name: { app_opened: 3, catalog_updated: 1, export_done: 5, tab_selected: 3, usage_log_cleared: 2 },
  events_per_day: { "2026-12-01": 5, "2026-12-02": 3, "2026-12-03": 6 },
  numeric_fields: [
    { event: "catalog_updated", key: "print_count", count: 1, median: 120276, p90: 120276 },
    { event: "catalog_updated", key: "unresolved_copies", count: 1, median: 0, p90: 0 },
    { event: "export_done", key: "item_count", count: 5, median: 3, p90: 4.6 },
    { event: "usage_log_cleared", key: "removed_count", count: 2, median: 25, p90: 37 },
  ],
};

const SAMPLE_TEXT = `Date range: 2026-12-01T09:00:00.120Z to 2026-12-03T18:33:00.000Z
Events: 14
Sessions: 3

Events by name:
  app_opened         3
  catalog_updated    1
  export_done        5
  tab_selected       3
  usage_log_cleared  2

Events per day (UTC):
  2026-12-01  5
  2026-12-02  3
  2026-12-03  6

Numeric payload fields:
  Field                              Count  Median     P90
  catalog_updated.print_count            1  120276  120276
  catalog_updated.unresolved_copies      1       0       0
  export_done.item_count                 5       3     4.6
  usage_log_cleared.removed_count        2      25      37
`;

describe("percentile (linear between the closest ranks)", () => {
  test("one value is its own median and 90th percentile", () => {
    assert.equal(percentile([7], 0.5), 7);
    assert.equal(percentile([7], 0.9), 7);
  });

  test("an even count's median is the mean of the two middle values", () => {
    assert.equal(percentile([40, 10], 0.5), 25);
    assert.equal(percentile([1, 2, 3, 4], 0.5), 2.5);
  });

  test("an odd count's median is the middle value", () => {
    assert.equal(percentile([5, 1, 3], 0.5), 3);
  });

  test("the 90th percentile interpolates at (n - 1) × 0.9", () => {
    // Sorted 1, 1, 3, 4, 5: rank 3.6 lies 0.6 of the way from 4 to 5.
    assert.equal(percentile([3, 1, 4, 1, 5], 0.9), 4.6);
    // Rank 0.9 of 10, 40.
    assert.equal(percentile([10, 40], 0.9), 37);
    // Rank 9 of 1 to 11 lands exactly on 10.
    assert.equal(percentile([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11], 0.9), 10);
  });

  test("results are rounded to three decimal places", () => {
    // Rank 2.7 of 10, 20, 30, 40 is 37 plus floating-point noise before rounding.
    assert.equal(percentile([10, 20, 30, 40], 0.9), 37);
    assert.equal(percentile([0.1, 0.2], 0.5), 0.15);
    assert.equal(percentile([0, 1, 2], 1 / 3), 0.667);
  });

  test("an empty list has no percentile", () => {
    assert.equal(percentile([], 0.5), null);
    assert.equal(percentile([], 0.9), null);
  });

  test("the input is not reordered", () => {
    const values = [3, 1, 2];
    percentile(values, 0.5);
    assert.deepEqual(values, [3, 1, 2]);
  });
});

describe("the sample export", () => {
  test("the text report holds the date range, sessions, per-event and per-day counts, and numeric fields", () => {
    const result = run([SAMPLE]);
    assert.equal(result.code, 0, result.stderr);
    assert.equal(result.stderr, "");
    assert.equal(result.stdout, SAMPLE_TEXT);
  });

  test("--json gives the same numbers", () => {
    const result = run([SAMPLE, "--json"]);
    assert.equal(result.code, 0, result.stderr);
    assert.deepEqual(JSON.parse(result.stdout), SAMPLE_REPORT);
    assert.equal(formatText(JSON.parse(result.stdout)), SAMPLE_TEXT);
  });

  test("--json may come before the file", () => {
    const result = run(["--json", SAMPLE]);
    assert.equal(result.code, 0, result.stderr);
    assert.deepEqual(JSON.parse(result.stdout), SAMPLE_REPORT);
  });

  test("pnpm's command runs it from the command line", () => {
    const result = spawnSync(process.execPath, [SCRIPT, SAMPLE], { encoding: "utf8" });
    assert.equal(result.status, 0, result.stderr);
    assert.equal(result.stdout, SAMPLE_TEXT);
  });
});

describe("the Swift golden export", () => {
  test("is read in the app's own format", () => {
    const result = run([GOLDEN, "--json"]);
    assert.equal(result.code, 0, result.stderr);
    assert.deepEqual(JSON.parse(result.stdout), {
      date_range: { first: "2026-12-08T10:15:00.120Z", last: "2026-12-08T10:15:05.000Z" },
      event_count: 2,
      session_count: 1,
      events_by_name: { app_opened: 1, tab_selected: 1 },
      events_per_day: { "2026-12-08": 2 },
      numeric_fields: [],
    });
  });

  test("a report with no numeric field says so", () => {
    const result = run([GOLDEN]);
    assert.equal(result.code, 0, result.stderr);
    assert.match(result.stdout, /\nNumeric payload fields:\n {2}none\n$/);
  });
});

describe("numeric fields", () => {
  test("only numbers count: booleans and tokens are not numeric fields, and a missing key is not a value", () => {
    const report = summarize(
      parseExport(
        exportText([
          event({ name: "probe", payload: { flag: true, kind: "a", ratio: 0.25 } }),
          event({ name: "probe", payload: { flag: false, kind: "b" } }),
          event({ name: "probe", payload: { ratio: 0.75 } }),
        ]),
      ).events,
    );
    assert.deepEqual(report.numeric_fields, [{ event: "probe", key: "ratio", count: 2, median: 0.5, p90: 0.7 }]);
  });

  test("the same key under two events is two fields", () => {
    const report = summarize(
      parseExport(exportText([event({ name: "a_event", payload: { n: 1 } }), event({ name: "b_event", payload: { n: 9 } })])).events,
    );
    assert.deepEqual(
      report.numeric_fields.map((field) => `${field.event}.${field.key}`),
      ["a_event.n", "b_event.n"],
    );
  });
});

describe("an empty export", () => {
  test("reports no range, no sessions, and none in each list", () => {
    const file = writeScratch(exportText([]));
    const json = run([file, "--json"]);
    assert.equal(json.code, 0, json.stderr);
    assert.deepEqual(JSON.parse(json.stdout), {
      date_range: null,
      event_count: 0,
      session_count: 0,
      events_by_name: {},
      events_per_day: {},
      numeric_fields: [],
    });
    const text = run([file]);
    assert.equal(text.code, 0, text.stderr);
    assert.equal(
      text.stdout,
      "Date range: none\nEvents: 0\nSessions: 0\n\nEvents by name:\n  none\n\nEvents per day (UTC):\n  none\n\nNumeric payload fields:\n  none\n",
    );
  });
});

describe("refusals", () => {
  const refused = (text, reason) => {
    const file = writeScratch(text);
    const result = run([file]);
    assert.equal(result.code, 1);
    assert.equal(result.stdout, "");
    assert.equal(result.stderr, `${file} is not a Grimoire usage events export: ${reason}.`);
  };

  test("a header with another format exits 1", () => {
    refused(exportText([event()], { format: "grimoire-scan-records" }), "line 1 is not a grimoire-usage-events version 1 header");
  });

  test("a header with another version exits 1", () => {
    refused(exportText([event()], { version: 2 }), "line 1 is not a grimoire-usage-events version 1 header");
  });

  test("a header that is not JSON exits 1", () => {
    refused("format,version\n", "line 1 is not a grimoire-usage-events version 1 header");
  });

  test("an empty file exits 1", () => {
    refused("", "the file is empty");
  });

  test("a header without a whole event count exits 1", () => {
    refused(exportText([event()], { event_count: "1" }), "the header's event_count is not a whole number");
  });

  test("an event count that differs from the lines exits 1", () => {
    refused(exportText([event()], { event_count: 2 }), "the header's event_count is 2 but the file holds 1 event");
  });

  test("an event line that is not JSON exits 1", () => {
    refused(`${JSON.stringify({ ...HEADER, event_count: 1 })}\nnot json\n`, "line 2 is not a JSON object");
  });

  test("a blank line between events exits 1", () => {
    refused(`${JSON.stringify({ ...HEADER, event_count: 1 })}\n\n${JSON.stringify(event())}\n`, "line 2 is not a JSON object");
  });

  for (const [field, value] of [
    ["name", "App Opened"],
    ["name", undefined],
    ["occurred_at", "2026-12-08T10:15:00Z"],
    ["session_id", ""],
    ["payload", ["cold_start"]],
    ["payload", null],
  ]) {
    test(`an event whose ${field} is ${JSON.stringify(value) ?? "missing"} exits 1`, () => {
      refused(exportText([event(), event({ [field]: value })]), `line 3 has no valid ${field}`);
    });
  }
});

describe("the command line", () => {
  test("a missing file exits 1", () => {
    const file = path.join(scratch, "missing.jsonl");
    const result = run([file]);
    assert.equal(result.code, 1);
    assert.equal(result.stdout, "");
    assert.equal(result.stderr, `Cannot read ${file}: ENOENT.`);
  });

  test("a missing file exits 1 from the command line too", () => {
    const result = spawnSync(process.execPath, [SCRIPT, path.join(scratch, "missing.jsonl")], { encoding: "utf8" });
    assert.equal(result.status, 1);
    assert.equal(result.stdout, "");
  });

  for (const args of [[], ["--csv", SAMPLE], [SAMPLE, SAMPLE]]) {
    test(`${JSON.stringify(args)} prints the usage and exits 1`, () => {
      const result = run(args);
      assert.equal(result.code, 1);
      assert.equal(result.stdout, "");
      assert.equal(result.stderr, USAGE);
    });
  }

  test("reads only the file it is given", () => {
    assert.doesNotMatch(readFileSync(SCRIPT, "utf8"), /\b(?:fetch|https?:|node:(?:http|https|net|dgram|child_process))\b/);
  });
});
