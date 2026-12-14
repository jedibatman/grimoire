// `pnpm ios:events-report <file> [--json]`: summarizes a usage log export from the iPhone app
// (design, Decision 9, "Mac report"; the file format is Interfaces, "Usage Log Export").
//
// It prints the date range of the events' `occurred_at`, the number of distinct sessions, each
// event name's count, the events per UTC day, and, for each numeric payload field (an event
// name and key whose value is a JSON number), its count, median, and 90th percentile. A
// percentile interpolates linearly between the two closest ranks: rank (n - 1) × p of the
// sorted values, so an even count's median is the mean of the two middle values. Percentiles
// are rounded to three decimal places, halves away from zero. With --json it prints the same numbers as JSON.
//
// It reads only the file it is given and refuses, with exit 1, a file it cannot read or that
// is not a `grimoire-usage-events` version 1 export. A usage error also exits 1.
import { readFileSync, realpathSync } from "node:fs";
import { fileURLToPath } from "node:url";

export const FORMAT = "grimoire-usage-events";
export const VERSION = 1;
export const USAGE = "Usage: pnpm ios:events-report <file> [--json]";

const EVENT_NAME = /^[a-z][a-z0-9_]{0,63}$/;
const OCCURRED_AT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$/;

export class ExportError extends Error {}

const isObject = (value) => typeof value === "object" && value !== null && !Array.isArray(value);
// Rounds to three decimal places, halves away from zero, so -x rounds to the negative of x.
const round3 = (value) => {
  const rounded = (Math.sign(value) * Math.round(Math.abs(value) * 1000)) / 1000;
  return Object.is(rounded, -0) ? 0 : rounded;
};
const byCodePoint = (a, b) => (a < b ? -1 : a > b ? 1 : 0);

// The p-quantile (0 ≤ p ≤ 1) of `values`, linear between the closest ranks; null when empty.
export function percentile(values, p) {
  if (values.length === 0) return null;
  const sorted = [...values].sort((a, b) => a - b);
  const rank = (sorted.length - 1) * p;
  const lower = Math.floor(rank);
  const upper = Math.min(lower + 1, sorted.length - 1);
  return round3(sorted[lower] + (rank - lower) * (sorted[upper] - sorted[lower]));
}

function parseLine(line, number) {
  try {
    const value = JSON.parse(line);
    if (isObject(value)) return value;
  } catch {
    // Reported below as not a JSON object.
  }
  if (number === 1) throw new ExportError(`line 1 is not a ${FORMAT} version ${VERSION} header`);
  throw new ExportError(`line ${number} is not a JSON object`);
}

// Reads an export's text into its header and events; throws ExportError naming the problem.
export function parseExport(text) {
  const lines = text.split("\n");
  if (lines.at(-1) === "") lines.pop();
  if (lines.length === 0) throw new ExportError("the file is empty");

  const header = parseLine(lines[0], 1);
  if (header.format !== FORMAT || header.version !== VERSION) {
    throw new ExportError(`line 1 is not a ${FORMAT} version ${VERSION} header`);
  }
  if (!Number.isSafeInteger(header.event_count) || header.event_count < 0) {
    throw new ExportError("the header's event_count is not a whole number");
  }

  const events = lines.slice(1).map((line, index) => {
    const number = index + 2;
    const event = parseLine(line, number);
    const invalid = (field) => new ExportError(`line ${number} has no valid ${field}`);
    if (typeof event.name !== "string" || !EVENT_NAME.test(event.name)) throw invalid("name");
    if (typeof event.occurred_at !== "string" || !OCCURRED_AT.test(event.occurred_at)) throw invalid("occurred_at");
    if (typeof event.session_id !== "string" || event.session_id === "") throw invalid("session_id");
    if (!isObject(event.payload)) throw invalid("payload");
    return event;
  });

  if (events.length !== header.event_count) {
    const held = `${events.length} event${events.length === 1 ? "" : "s"}`;
    throw new ExportError(`the header's event_count is ${header.event_count} but the file holds ${held}`);
  }
  return { header, events };
}

const countBy = (items, key) => {
  const counts = new Map();
  for (const item of items) counts.set(key(item), (counts.get(key(item)) ?? 0) + 1);
  return Object.fromEntries([...counts].sort(([a], [b]) => byCodePoint(a, b)));
};

// The report's numbers, in the shape --json prints.
export function summarize(events) {
  const times = events.map((event) => event.occurred_at).sort(byCodePoint);
  const fields = new Map();
  for (const event of events) {
    for (const [key, value] of Object.entries(event.payload)) {
      if (typeof value !== "number" || !Number.isFinite(value)) continue;
      const id = `${event.name}.${key}`;
      if (!fields.has(id)) fields.set(id, { event: event.name, key, values: [] });
      fields.get(id).values.push(value);
    }
  }
  return {
    date_range: times.length === 0 ? null : { first: times[0], last: times.at(-1) },
    event_count: events.length,
    session_count: new Set(events.map((event) => event.session_id)).size,
    events_by_name: countBy(events, (event) => event.name),
    events_per_day: countBy(events, (event) => event.occurred_at.slice(0, 10)),
    numeric_fields: [...fields.values()]
      .sort((a, b) => byCodePoint(a.event, b.event) || byCodePoint(a.key, b.key))
      .map(({ event, key, values }) => ({
        event,
        key,
        count: values.length,
        median: percentile(values, 0.5),
        p90: percentile(values, 0.9),
      })),
  };
}

// Left-aligns the first column and right-aligns the rest, two spaces apart, indented two.
function table(rows) {
  const widths = rows[0].map((_, column) => Math.max(...rows.map((row) => String(row[column]).length)));
  return rows.map(
    (row) =>
      `  ${row
        .map((cell, column) => (column === 0 ? String(cell).padEnd(widths[0]) : String(cell).padStart(widths[column])))
        .join("  ")}`,
  );
}

const section = (title, rows) => [title, ...(rows.length === 0 ? ["  none"] : table(rows))];

// The text report for a summary.
export function formatText(report) {
  const range = report.date_range ? `${report.date_range.first} to ${report.date_range.last}` : "none";
  const fields = report.numeric_fields.map((field) => [`${field.event}.${field.key}`, field.count, field.median, field.p90]);
  const lines = [
    `Date range: ${range}`,
    `Events: ${report.event_count}`,
    `Sessions: ${report.session_count}`,
    "",
    ...section("Events by name:", Object.entries(report.events_by_name)),
    "",
    ...section("Events per day (UTC):", Object.entries(report.events_per_day)),
    "",
    ...section("Numeric payload fields:", fields.length === 0 ? [] : [["Field", "Count", "Median", "P90"], ...fields]),
  ];
  return `${lines.join("\n")}\n`;
}

// Runs the report; answers the exit code.
export function runEventsReport(
  args,
  { write = (text) => process.stdout.write(text), report = (line) => console.error(line) } = {},
) {
  const json = args.includes("--json");
  const rest = args.filter((arg) => arg !== "--json");
  if (rest.length !== 1 || rest[0].startsWith("--")) {
    report(USAGE);
    return 1;
  }
  const [file] = rest;
  let text;
  try {
    text = readFileSync(file, "utf8");
  } catch (error) {
    report(`Cannot read ${file}: ${error.code ?? error.message}.`);
    return 1;
  }
  let events;
  try {
    ({ events } = parseExport(text));
  } catch (error) {
    if (!(error instanceof ExportError)) throw error;
    report(`${file} is not a Grimoire usage events export: ${error.message}.`);
    return 1;
  }
  const summary = summarize(events);
  write(json ? `${JSON.stringify(summary, null, 2)}\n` : formatText(summary));
  return 0;
}

function invokedDirectly() {
  if (!process.argv[1]) return false;
  try {
    return realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url));
  } catch {
    return false;
  }
}

if (invokedDirectly()) {
  process.exitCode = runEventsReport(process.argv.slice(2));
}
