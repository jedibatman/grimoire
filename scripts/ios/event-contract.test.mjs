// The usage event contract (design, Decision 9; `ios-application` "Usage Event Contract"):
// the event tables in the `ios-application` and `ios-card-scanning` specs, main and active
// change deltas, agree with the event structs under
// src/ios/Packages/GrimoireEvents/Sources/, each `static let name: EventName = "<name>"`
// with its `// payload:` comment on the line above. An event in code must appear in a main
// spec or an active change; an event in a main spec must be in code; an event only in an
// active change may be missing from code; and an event on both sides must have the same
// payload keys, kinds, and token values. And no Swift file under src/ios outside
// GrimoireEvents (its sources, and its own tests) conforms to UsageEvent or EventToken.
import assert from "node:assert/strict";
import { existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { describe, test } from "node:test";
import { fileURLToPath } from "node:url";

const REPOSITORY_ROOT = fileURLToPath(new URL("../..", import.meta.url));

// The capabilities whose specs hold event tables ("Usage Event Contract").
const EVENT_CAPABILITIES = new Set(["ios-application", "ios-card-scanning"]);
const EVENT_SOURCES = "src/ios/Packages/GrimoireEvents/Sources";
const TABLE_HEADER = "| Event | Recorded When | Payload |";
const SEPARATOR = /^\|(\s*:?-{3,}:?\s*\|){3}$/;
const KEY = /^[a-z][a-z0-9_]{0,31}$/;
const EVENT_CELL = /^`([a-z][a-z0-9_]{0,63})`$/;
const NAME_LINE = /^\s*(?:public\s+)?static\s+let\s+name\s*:\s*EventName\s*=\s*"([^"]*)"\s*$/;
const PAYLOAD_COMMENT = /^\s*\/\/ payload: (.*)$/;
const USAGE_EVENT_STRUCT = /\bstruct\s+\w+\s*:[^{]*\bUsageEvent\b/g;
// Attributes (with any arguments, such as `@available(iOS 27, *)`) and modifiers before a
// declaration keyword.
const PREFIX =
  String.raw`^[ \t]*(?:@[\w.]+(?:\([^)]*\))?\s+)*(?:(?:public|internal|private|fileprivate|package|open|final|indirect)\s+)*`;
// A type or extension declaration through its opening brace: name, then the inheritance
// clause (with any where clause).
const DECLARATION = new RegExp(String.raw`${PREFIX}(?:struct|enum|class|actor|extension)\s+([\w.]+)(?:<[^>{]*>)?\s*:([^{]*)\{`, "gm");
// A protocol declaration through its opening brace, and a typealias through its line end.
const PROTOCOL_DECLARATION = new RegExp(String.raw`${PREFIX}protocol\s+(\w+)([^{]*)\{`, "gm");
const TYPEALIAS_DECLARATION = new RegExp(String.raw`${PREFIX}typealias\s+(\w+)(?:<[^>=]*>)?\s*=([^\n]*)`, "gm");
const EVENT_PROTOCOL = /\b(UsageEvent|EventToken)\b/;
// Only these folders under src/ios may conform to UsageEvent or EventToken.
const CONFORMANCE_HOMES = ["src/ios/Packages/GrimoireEvents/Sources", "src/ios/Packages/GrimoireEvents/Tests"];

// Parses a Payload cell or `// payload:` comment in the grammar of Decision 9 into a Map
// of key to { kind, tokens }. Throws an Error naming what breaks the grammar.
function parsePayload(cell) {
  const text = cell.trim();
  const items = new Map();
  if (text === "none") return items;
  for (const raw of text.split(";")) {
    const item = raw.trim();
    const match = /^`([^`]*)` (int|number|bool|token: (.+))$/.exec(item);
    if (!match) throw new Error(`"${item}" is not \`key\` int, number, bool, or token: values`);
    const [, key, kind, list] = match;
    if (!KEY.test(key)) throw new Error(`"${key}" is not a payload key`);
    if (items.has(key)) throw new Error(`"${key}" appears twice`);
    if (list === undefined) {
      items.set(key, { kind, tokens: null });
      continue;
    }
    const tokens = new Set();
    for (const value of list.split(",")) {
      const token = /^`([^`]*)`$/.exec(value.trim())?.[1];
      if (token === undefined || !KEY.test(token)) throw new Error(`"${value.trim()}" is not a token value in a code span`);
      if (tokens.has(token)) throw new Error(`token "${token}" appears twice`);
      tokens.add(token);
    }
    items.set(key, { kind: "token", tokens });
  }
  return items;
}

function relativePath(root, file) {
  return path.relative(root, file).split(path.sep).join("/");
}

function filesUnder(directory, extension) {
  if (!existsSync(directory)) return [];
  const files = [];
  for (const entry of readdirSync(directory, { withFileTypes: true }).sort((a, b) => (a.name < b.name ? -1 : 1))) {
    const full = path.join(directory, entry.name);
    if (entry.isDirectory()) files.push(...filesUnder(full, extension));
    else if (entry.name.endsWith(extension)) files.push(full);
  }
  return files;
}

// The spec files to read: [file, isMain] for the event capabilities in openspec/specs and
// in every change folder but archive/.
function specFiles(root) {
  const files = [];
  const specs = path.join(root, "openspec", "specs");
  for (const capability of EVENT_CAPABILITIES) {
    for (const file of filesUnder(path.join(specs, capability), ".md")) files.push([file, true]);
  }
  const changes = path.join(root, "openspec", "changes");
  const changeNames = existsSync(changes)
    ? readdirSync(changes, { withFileTypes: true }).filter((entry) => entry.isDirectory() && entry.name !== "archive")
    : [];
  for (const change of changeNames.map((entry) => entry.name).sort()) {
    for (const capability of EVENT_CAPABILITIES) {
      for (const file of filesUnder(path.join(changes, change, "specs", capability), ".md")) files.push([file, false]);
    }
  }
  return files;
}

function cells(line) {
  return line.trim().replace(/^\|/, "").replace(/\|$/, "").split("|").map((cell) => cell.trim());
}

// Reads every event table in `file`: a table any of whose header cells is Event or Payload.
function readSpecTables(root, file, isMain, rows, problems) {
  const relative = relativePath(root, file);
  const lines = readFileSync(file, "utf8").split("\n");
  for (let index = 0; index < lines.length; index += 1) {
    if (!lines[index].trimStart().startsWith("|") || (index > 0 && lines[index - 1].trimStart().startsWith("|"))) continue;
    const header = cells(lines[index]);
    let end = index;
    while (end + 1 < lines.length && lines[end + 1].trimStart().startsWith("|")) end += 1;
    if (header.includes("Event") || header.includes("Payload")) {
      if (lines[index].trim() !== TABLE_HEADER || !SEPARATOR.test(lines[index + 1]?.trim() ?? "")) {
        problems.push(`${relative}:${index + 1}: an event table's header must be "${TABLE_HEADER}".`);
      } else {
        for (let row = index + 2; row <= end; row += 1) {
          const location = `${relative}:${row + 1}`;
          const rowCells = cells(lines[row]);
          if (rowCells.length !== 3) {
            problems.push(`${location}: an event table row must have three cells.`);
            continue;
          }
          const event = EVENT_CELL.exec(rowCells[0])?.[1];
          if (event === undefined) {
            problems.push(`${location}: an Event cell must be one code span holding an event name.`);
            continue;
          }
          try {
            rows.push({ event, items: parsePayload(rowCells[2]), location, isMain });
          } catch (error) {
            problems.push(`${location}: the payload of "${event}" breaks the grammar: ${error.message}.`);
          }
        }
      }
    }
    index = end;
  }
}

// Reads every event declared under the GrimoireEvents sources.
function readCodeEvents(root, problems) {
  const events = new Map();
  for (const file of filesUnder(path.join(root, ...EVENT_SOURCES.split("/")), ".swift")) {
    const relative = relativePath(root, file);
    const text = readFileSync(file, "utf8");
    const lines = text.split("\n");
    let names = 0;
    for (let index = 0; index < lines.length; index += 1) {
      const comment = PAYLOAD_COMMENT.exec(lines[index]);
      if (comment && !NAME_LINE.test(lines[index + 1] ?? "")) {
        problems.push(`${relative}:${index + 1}: a // payload: comment must be on the line above an event's name.`);
      }
      const name = NAME_LINE.exec(lines[index])?.[1];
      if (name === undefined) continue;
      names += 1;
      const location = `${relative}:${index + 1}`;
      if (!EVENT_CELL.test(`\`${name}\``)) {
        problems.push(`${location}: "${name}" is not an event name.`);
        continue;
      }
      const above = PAYLOAD_COMMENT.exec(lines[index - 1] ?? "");
      if (!above) {
        problems.push(`${location}: event "${name}" has no // payload: comment on the line above.`);
        continue;
      }
      let items;
      try {
        items = parsePayload(above[1]);
      } catch (error) {
        problems.push(`${relative}:${index}: the payload of "${name}" breaks the grammar: ${error.message}.`);
        continue;
      }
      if (events.has(name)) {
        problems.push(`Event "${name}" is declared twice: ${events.get(name).location} and ${location}.`);
        continue;
      }
      events.set(name, { items, location });
    }
    const structs = text.match(USAGE_EVENT_STRUCT)?.length ?? 0;
    if (structs !== names) {
      problems.push(
        `${relative}: declares ${structs} UsageEvent struct${structs === 1 ? "" : "s"} but ${names} readable event name${names === 1 ? "" : "s"}.`,
      );
    }
  }
  return events;
}

// Every Swift file under src/ios outside the conformance homes and hidden folders (such as
// .build, which holds dependency checkouts) that declares a UsageEvent or EventToken
// conformance, a protocol refining either, or a typealias naming either: free text could
// enter a payload through a token type declared there.
function checkConformanceHomes(root, problems) {
  const visit = (directory) => {
    const relative = relativePath(root, directory);
    if (!existsSync(directory) || CONFORMANCE_HOMES.includes(relative)) return;
    for (const entry of readdirSync(directory, { withFileTypes: true }).sort((a, b) => (a.name < b.name ? -1 : 1))) {
      if (entry.name.startsWith(".")) continue;
      const full = path.join(directory, entry.name);
      if (entry.isDirectory()) visit(full);
      else if (entry.name.endsWith(".swift")) {
        const text = readFileSync(full, "utf8");
        const forms = [
          [DECLARATION, () => "conforms"],
          [PROTOCOL_DECLARATION, (name) => `refines ${name}`],
          [TYPEALIAS_DECLARATION, (name) => `names ${name}`],
        ];
        for (const [pattern, verb] of forms) {
          for (const match of text.matchAll(pattern)) {
            const named = EVENT_PROTOCOL.exec(match[2])?.[1];
            if (named === undefined) continue;
            const line = text.slice(0, match.index).split("\n").length;
            problems.push(
              `${relativePath(root, full)}:${line}: ${match[1]} ${verb(named)} outside GrimoireEvents/Sources; only GrimoireEvents declares events and tokens.`,
            );
          }
        }
      }
    }
  };
  visit(path.join(root, "src", "ios"));
}

function describeKind(item) {
  return item.kind === "token" ? `token values ${[...item.tokens].sort().join(", ")}` : item.kind;
}

// Answers a list of problems, one line each; empty when the contract holds.
function checkEventContract(root) {
  const problems = [];
  const rows = [];
  for (const [file, isMain] of specFiles(root)) readSpecTables(root, file, isMain, rows, problems);
  const code = readCodeEvents(root, problems);
  checkConformanceHomes(root, problems);

  for (const [event, declared] of code) {
    const listed = rows.filter((row) => row.event === event);
    if (listed.length === 0) {
      problems.push(`Event "${event}" (${declared.location}) appears in no main spec and no active change.`);
    }
    for (const row of listed) {
      const where = `code (${declared.location})`;
      for (const [key, item] of row.items) {
        const other = declared.items.get(key);
        if (!other) problems.push(`Event "${event}" key "${key}": in ${row.location} but not in ${where}.`);
        else if (describeKind(item) !== describeKind(other)) {
          problems.push(`Event "${event}" key "${key}": ${describeKind(item)} in ${row.location} but ${describeKind(other)} in ${where}.`);
        }
      }
      for (const key of declared.items.keys()) {
        if (!row.items.has(key)) problems.push(`Event "${event}" key "${key}": in ${where} but not in ${row.location}.`);
      }
    }
  }
  for (const row of rows) {
    if (row.isMain && !code.has(row.event)) {
      problems.push(`Event "${row.event}" (${row.location}) is in a main spec but missing from code.`);
    }
  }
  return problems;
}

// ---------------------------------------------------------------------------------------

function withTree(files, check) {
  const root = mkdtempSync(path.join(tmpdir(), "grimoire-event-contract-"));
  try {
    for (const [relative, text] of Object.entries(files)) {
      const file = path.join(root, ...relative.split("/"));
      mkdirSync(path.dirname(file), { recursive: true });
      writeFileSync(file, text);
    }
    check(checkEventContract(root));
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
}

const HEADER = "| Event | Recorded When | Payload |\n| --- | --- | --- |\n";
const SOURCES = "src/ios/Packages/GrimoireEvents/Sources/GrimoireEvents";
const MAIN_SPEC = "openspec/specs/ios-application/spec.md";
const ACTIVE_SPEC = "openspec/changes/add-later/specs/ios-application/spec.md";

// A spec file holding one event table with `rows` ([event, payload cell]).
function spec(rows, { header = HEADER, requirement = "### Requirement: Some Usage Events" } = {}) {
  const body = rows.map(([event, payload]) => `| \`${event}\` | Something happens | ${payload} |`).join("\n");
  return `## Requirements\n\n${requirement}\nThe app SHALL record these events:\n\n${header}${body}\n\n#### Scenario: One\n- **WHEN** a\n- **THEN** b\n`;
}

// A Swift file declaring one event struct per [StructName, event, payload comment].
function swift(events) {
  return events
    .map(
      ([structName, event, payload]) =>
        `public struct ${structName}: UsageEvent {\n    // payload: ${payload}\n    public static let name: EventName = "${event}"\n    public var payload: EventPayload { EventPayload() }\n}\n`,
    )
    .join("\n");
}

const OPENED = ["AppOpened", "app_opened", "`cold_start` bool; `new_session` bool"];
const TAB = ["TabSelected", "tab_selected", "`tab` token: `collection`, `search`"];

describe("usage event contract", () => {
  test("the real tree holds the contract", () => {
    assert.deepEqual(checkEventContract(REPOSITORY_ROOT), []);
  });

  test("matching code and a main spec pass", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([OPENED, TAB]),
      [MAIN_SPEC]: spec([OPENED.slice(1), TAB.slice(1)]),
    };
    withTree(files, (problems) => assert.deepEqual(problems, []));
  });

  test("an event in code but in no main spec or active change fails", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([OPENED, TAB]),
      [MAIN_SPEC]: spec([OPENED.slice(1)]),
    };
    withTree(files, (problems) => {
      assert.deepEqual(problems, [
        `Event "tab_selected" (${SOURCES}/AppEvents.swift:9) appears in no main spec and no active change.`,
      ]);
    });
  });

  test("an event in code listed only by an archived change fails", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([OPENED]),
      "openspec/changes/archive/2026-12-01-old/specs/ios-application/spec.md": spec([OPENED.slice(1)]),
    };
    withTree(files, (problems) => {
      assert.deepEqual(problems, [
        `Event "app_opened" (${SOURCES}/AppEvents.swift:3) appears in no main spec and no active change.`,
      ]);
    });
  });

  test("an event in a main spec but not in code fails", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([OPENED]),
      [MAIN_SPEC]: spec([OPENED.slice(1), TAB.slice(1)]),
    };
    withTree(files, (problems) => {
      assert.deepEqual(problems, [`Event "tab_selected" (${MAIN_SPEC}:9) is in a main spec but missing from code.`]);
    });
  });

  test("an event only in an active change's delta and not in code passes", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([OPENED]),
      [MAIN_SPEC]: spec([OPENED.slice(1)]),
      [ACTIVE_SPEC]: spec([TAB.slice(1), ["copy_added", "`count` int"]], { requirement: "### Requirement: Later Events" }),
      "openspec/changes/add-scanning/specs/ios-card-scanning/spec.md": spec([["scan_started", "`online` bool"]]),
    };
    withTree(files, (problems) => assert.deepEqual(problems, []));
  });

  test("an event in code and an active change's delta is compared with it", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([OPENED]),
      [ACTIVE_SPEC]: spec([["app_opened", "`cold_start` bool"]]),
    };
    withTree(files, (problems) => {
      assert.deepEqual(problems, [
        `Event "app_opened" key "new_session": in code (${SOURCES}/AppEvents.swift:3) but not in ${ACTIVE_SPEC}:8.`,
      ]);
    });
  });

  test("a payload key that differs fails and names the event and key", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([OPENED]),
      [MAIN_SPEC]: spec([["app_opened", "`cold_start` bool; `is_new_session` bool"]]),
    };
    withTree(files, (problems) => {
      assert.deepEqual(problems.sort(), [
        `Event "app_opened" key "is_new_session": in ${MAIN_SPEC}:8 but not in code (${SOURCES}/AppEvents.swift:3).`,
        `Event "app_opened" key "new_session": in code (${SOURCES}/AppEvents.swift:3) but not in ${MAIN_SPEC}:8.`,
      ]);
    });
  });

  test("a payload kind that differs fails and names the event and key", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([OPENED]),
      [MAIN_SPEC]: spec([["app_opened", "`cold_start` int; `new_session` bool"]]),
    };
    withTree(files, (problems) => {
      assert.deepEqual(problems, [
        `Event "app_opened" key "cold_start": int in ${MAIN_SPEC}:8 but bool in code (${SOURCES}/AppEvents.swift:3).`,
      ]);
    });
  });

  test("a token value that differs fails and names the event and key", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([TAB]),
      [MAIN_SPEC]: spec([["tab_selected", "`tab` token: `collection`, `scan`"]]),
    };
    withTree(files, (problems) => {
      assert.deepEqual(problems, [
        `Event "tab_selected" key "tab": token values collection, scan in ${MAIN_SPEC}:8 but token values collection, search in code (${SOURCES}/AppEvents.swift:3).`,
      ]);
    });
  });

  test("token values in another order match", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([TAB]),
      [MAIN_SPEC]: spec([["tab_selected", "`tab` token: `search`, `collection`"]]),
    };
    withTree(files, (problems) => assert.deepEqual(problems, []));
  });

  test("a payload of none matches none", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([["Launched", "launched", "none"]]),
      [MAIN_SPEC]: spec([["launched", "none"]]),
    };
    withTree(files, (problems) => assert.deepEqual(problems, []));
  });

  test("a table whose header is not the event table header fails, naming the file and line", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([OPENED]),
      [MAIN_SPEC]: spec([OPENED.slice(1)], { header: "| Event | When | Payload |\n| --- | --- | --- |\n" }),
    };
    withTree(files, (problems) => {
      assert.ok(
        problems.includes(`${MAIN_SPEC}:6: an event table's header must be "| Event | Recorded When | Payload |".`),
        problems.join("\n"),
      );
    });
  });

  test("a payload cell that breaks the grammar fails, naming the file and line", () => {
    const broken = [
      "`cold_start` boolean",
      "`cold_start` bool, `new_session` bool",
      "`cold_start` token: collection",
      "`Cold` bool",
      "`cold_start` bool;",
      "`cold_start` bool; `cold_start` int",
      "None",
      "",
    ];
    for (const cell of broken) {
      const files = { [`${SOURCES}/AppEvents.swift`]: swift([OPENED]), [MAIN_SPEC]: spec([["app_opened", cell]]) };
      withTree(files, (problems) => {
        assert.ok(
          problems.some((problem) => problem.startsWith(`${MAIN_SPEC}:8: the payload of "app_opened" breaks the grammar`)),
          `${JSON.stringify(cell)}:\n${problems.join("\n")}`,
        );
      });
    }
  });

  test("an Event cell that is not one code span holding a name fails, naming the file and line", () => {
    for (const event of ["app_opened", "`App Opened`", "`a` `b`"]) {
      const text = spec([]).replace("| --- | --- | --- |\n", `| --- | --- | --- |\n| ${event} | Something | none |`);
      withTree({ [MAIN_SPEC]: text }, (problems) => {
        assert.deepEqual(problems, [`${MAIN_SPEC}:8: an Event cell must be one code span holding an event name.`], event);
      });
    }
  });

  test("a row without three cells fails, naming the file and line", () => {
    const text = spec([OPENED.slice(1)]).replace("| Something happens |", "|");
    withTree({ [MAIN_SPEC]: text }, (problems) => {
      assert.deepEqual(problems, [`${MAIN_SPEC}:8: an event table row must have three cells.`]);
    });
  });

  test("a payload comment that breaks the grammar fails, naming the file and line", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([["AppOpened", "app_opened", "`cold_start` boolean"]]),
      [MAIN_SPEC]: spec([OPENED.slice(1)]),
    };
    withTree(files, (problems) => {
      assert.ok(
        problems.some((problem) => problem.startsWith(`${SOURCES}/AppEvents.swift:2: the payload of "app_opened" breaks the grammar`)),
        problems.join("\n"),
      );
    });
  });

  test("an event name without a payload comment on the line above fails", () => {
    const text = swift([OPENED]).replace("    // payload: `cold_start` bool; `new_session` bool\n", "");
    withTree({ [`${SOURCES}/AppEvents.swift`]: text, [MAIN_SPEC]: spec([OPENED.slice(1)]) }, (problems) => {
      assert.ok(
        problems.includes(`${SOURCES}/AppEvents.swift:2: event "app_opened" has no // payload: comment on the line above.`),
        problems.join("\n"),
      );
    });
  });

  test("a payload comment that is not on the line above a name fails", () => {
    const text = swift([OPENED]).replace("bool\n    public static let", "bool\n\n    public static let");
    withTree({ [`${SOURCES}/AppEvents.swift`]: text, [MAIN_SPEC]: spec([OPENED.slice(1)]) }, (problems) => {
      assert.deepEqual(problems, [
        `${SOURCES}/AppEvents.swift:2: a // payload: comment must be on the line above an event's name.`,
        `${SOURCES}/AppEvents.swift:4: event "app_opened" has no // payload: comment on the line above.`,
        `Event "app_opened" (${MAIN_SPEC}:8) is in a main spec but missing from code.`,
      ]);
    });
  });

  test("a usage event struct whose name the check cannot read fails", () => {
    const text = swift([OPENED]).replace(
      'public static let name: EventName = "app_opened"',
      'public static var name: EventName { "app_opened" }',
    );
    withTree({ [`${SOURCES}/AppEvents.swift`]: text, [MAIN_SPEC]: spec([]) }, (problems) => {
      assert.ok(
        problems.includes(`${SOURCES}/AppEvents.swift: declares 1 UsageEvent struct but 0 readable event names.`),
        problems.join("\n"),
      );
    });
  });

  test("an event declared twice in code fails", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([OPENED]),
      [`${SOURCES}/MoreEvents.swift`]: swift([["Opened", "app_opened", "`cold_start` bool; `new_session` bool"]]),
      [MAIN_SPEC]: spec([OPENED.slice(1)]),
    };
    withTree(files, (problems) => {
      assert.deepEqual(problems, [
        `Event "app_opened" is declared twice: ${SOURCES}/AppEvents.swift:3 and ${SOURCES}/MoreEvents.swift:3.`,
      ]);
    });
  });

  test("a UsageEvent or EventToken conformance outside GrimoireEvents fails", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([OPENED]),
      [MAIN_SPEC]: spec([OPENED.slice(1)]),
      "src/ios/Grimoire/Shell/Sneaky.swift":
        "import GrimoireEvents\n\nstruct Sneaky: EventToken {\n    var rawValue: String\n    static var allCases: [Sneaky] { [] }\n}\n",
      "src/ios/Grimoire/Shell/Later.swift": "public struct Later:\n    Equatable, UsageEvent {}\n",
      "src/ios/Packages/GrimoireData/Sources/GrimoireData/Kinds.swift": "enum Kind: String {}\n\nextension Kind: CaseIterable, EventToken {}\n",
      "src/ios/GrimoireTests/Fake.swift": "private enum Fake: String, GrimoireEvents.EventToken { case one }\n",
      "src/ios/Grimoire/Shell/Generic.swift": "func send<T: EventToken>(_ value: T) {}\nfunc log(_ event: some UsageEvent) {}\n",
      "src/ios/Packages/GrimoireEvents/Tests/GrimoireEventsTests/Probe.swift": "private enum Shade: String, EventToken { case dark }\n",
      "src/ios/Packages/GrimoireData/.build/checkouts/Other/Sources/Other.swift": "struct Elsewhere: UsageEvent {}\n",
    };
    withTree(files, (problems) => {
      const outside = "conforms outside GrimoireEvents/Sources; only GrimoireEvents declares events and tokens.";
      assert.deepEqual(problems.sort(), [
        `src/ios/Grimoire/Shell/Later.swift:1: Later ${outside}`,
        `src/ios/Grimoire/Shell/Sneaky.swift:3: Sneaky ${outside}`,
        `src/ios/GrimoireTests/Fake.swift:1: Fake ${outside}`,
        `src/ios/Packages/GrimoireData/Sources/GrimoireData/Kinds.swift:3: Kind ${outside}`,
      ]);
    });
  });

  test("a refining protocol, a typealias, or an attributed declaration outside GrimoireEvents fails", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([OPENED]),
      [MAIN_SPEC]: spec([OPENED.slice(1)]),
      "src/ios/Grimoire/Shell/Protocols.swift":
        "protocol FreeToken: EventToken {}\n\npublic protocol LaterEvent: Sendable, UsageEvent {\n    var note: String { get }\n}\n",
      "src/ios/Grimoire/Shell/Aliases.swift": "typealias Token = EventToken\npublic typealias Event = Sendable & UsageEvent\n",
      "src/ios/Grimoire/Shell/Attributed.swift":
        "@available(iOS 27, *) struct Available: EventToken {}\n@MainActor @available(iOS 27, *)\nfinal class Marked: UsageEvent {}\n",
      "src/ios/Grimoire/Shell/Unrelated.swift": "protocol Plain: Sendable {}\ntypealias Count = Int\n",
      "src/ios/Packages/GrimoireEvents/Tests/GrimoireEventsTests/Alias.swift": "typealias Token = EventToken\n",
    };
    withTree(files, (problems) => {
      const outside = "outside GrimoireEvents/Sources; only GrimoireEvents declares events and tokens.";
      assert.deepEqual(problems.sort(), [
        `src/ios/Grimoire/Shell/Aliases.swift:1: Token names EventToken ${outside}`,
        `src/ios/Grimoire/Shell/Aliases.swift:2: Event names UsageEvent ${outside}`,
        `src/ios/Grimoire/Shell/Attributed.swift:1: Available conforms ${outside}`,
        `src/ios/Grimoire/Shell/Attributed.swift:2: Marked conforms ${outside}`,
        `src/ios/Grimoire/Shell/Protocols.swift:1: FreeToken refines EventToken ${outside}`,
        `src/ios/Grimoire/Shell/Protocols.swift:3: LaterEvent refines UsageEvent ${outside}`,
      ]);
    });
  });

  test("tables in other capabilities are not event tables", () => {
    const files = {
      "openspec/specs/analytics-and-operations/spec.md": "| Event | Allowed surfaces | Context |\n| --- | --- | --- |\n| `x` | y | z |\n",
      [`${SOURCES}/AppEvents.swift`]: swift([OPENED]),
      [MAIN_SPEC]: spec([OPENED.slice(1)]),
    };
    withTree(files, (problems) => assert.deepEqual(problems, []));
  });
});
