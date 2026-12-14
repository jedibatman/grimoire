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
// The same line with its string literal blanked (see codeOnly).
const NAME_CODE = /^\s*(?:public\s+)?static\s+let\s+name\s*:\s*EventName\s*=\s*" *"\s*$/;
const PAYLOAD_COMMENT = /^\s*\/\/ payload: (.*)$/;
// The start of a type, extension, or protocol declaration: keyword and name. readSwiftFile
// skips any generic parameters (nested angle brackets included) and reads the rest (an
// inheritance clause and any where clause) up to the opening brace. Whatever precedes the
// keyword (attributes, modifiers) does not matter.
const DECLARATION = /\b(struct|enum|class|actor|extension|protocol)\s+([A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*)/g;
// Words after `class` that make it a modifier (`class func`), not a declaration.
const NOT_TYPE_NAMES = new Set(["func", "var", "let", "init", "deinit", "subscript", "override", "final", "static", "required", "convenience", "nonisolated", "public", "internal", "private", "fileprivate", "package", "open"]);
const TYPEALIAS_DECLARATION = /\btypealias\s+(\w+)/g;
// A call to `set(`, as `payload.set(` or bare; not a declaration (`func set(`), a property
// observer (`didSet`), or a setter (`set(newValue) {`, which readCodeEvents skips).
const SET_CALL = /(?<!\bfunc\s+)(?<![\w$])set\s*\(/g;
const SETTER = /^\s*\w+\s*\)\s*\{/;
const ROOTS = ["UsageEvent", "EventToken", "EventPayload"];
// The one file allowed to extend EventPayload.
const PAYLOAD_HOME = "src/ios/Packages/GrimoireEvents/Sources/GrimoireEvents/UsageEvent.swift";
// Only these folders under src/ios may conform to UsageEvent or EventToken.
const CONFORMANCE_HOMES = ["src/ios/Packages/GrimoireEvents/Sources", "src/ios/Packages/GrimoireEvents/Tests"];

// The text with every comment and the contents of every string literal blanked (each
// character but a line end becomes a space), so offsets and line numbers stay as they are
// and declarations are matched on code alone. Handles nested block comments, multi-line and
// raw strings, and interpolations holding strings of their own.
function codeOnly(text) {
  const out = [...text];
  const blank = (from, to) => {
    for (let k = from; k < to && k < out.length; k += 1) if (out[k] !== "\n") out[k] = " ";
  };
  const stringStart = /(#*)("""|")/y;
  const stack = []; // { kind: "string", hashes, multiline } or { kind: "interpolation", depth }
  let i = 0;
  while (i < text.length) {
    const top = stack.at(-1);
    if (top?.kind === "string") {
      const escape = `\\${"#".repeat(top.hashes)}`;
      if (text.startsWith(`${escape}(`, i)) {
        i += escape.length + 1;
        stack.push({ kind: "interpolation", depth: 1 });
      } else if (text.startsWith(escape, i)) {
        blank(i, i + escape.length + 1);
        i += escape.length + 1;
      } else if (text.startsWith(`${top.multiline ? '"""' : '"'}${"#".repeat(top.hashes)}`, i)) {
        i += (top.multiline ? 3 : 1) + top.hashes;
        stack.pop();
      } else if (!top.multiline && text[i] === "\n") {
        stack.pop();
        i += 1;
      } else {
        blank(i, i + 1);
        i += 1;
      }
      continue;
    }
    if (text.startsWith("//", i)) {
      const lineEnd = text.indexOf("\n", i);
      const to = lineEnd === -1 ? text.length : lineEnd;
      blank(i, to);
      i = to;
      continue;
    }
    if (text.startsWith("/*", i)) {
      let depth = 0;
      do {
        if (text.startsWith("/*", i)) depth += 1;
        else if (text.startsWith("*/", i)) depth -= 1;
        const step = text.startsWith("/*", i) || text.startsWith("*/", i) ? 2 : 1;
        blank(i, i + step);
        i += step;
      } while (depth > 0 && i < text.length);
      continue;
    }
    stringStart.lastIndex = i;
    const opening = stringStart.exec(text);
    if (opening) {
      stack.push({ kind: "string", hashes: opening[1].length, multiline: opening[2] === '"""' });
      i += opening[0].length;
      continue;
    }
    if (top?.kind === "interpolation") {
      if (text[i] === "(") top.depth += 1;
      else if (text[i] === ")" && (top.depth -= 1) === 0) stack.pop();
    }
    i += 1;
  }
  return out.join("");
}

function lineOf(text, offset) {
  return text.slice(0, offset).split("\n").length;
}

// The offset just past the brace or parenthesis that closes the one at `open`, in code-only
// text.
function closing(code, open) {
  const [opener, closer] = code[open] === "(" ? ["(", ")"] : ["{", "}"];
  let depth = 0;
  for (let i = open; i < code.length; i += 1) {
    if (code[i] === opener) depth += 1;
    else if (code[i] === closer && (depth -= 1) === 0) return i + 1;
  }
  return code.length;
}

// The offset just past the generic clause opening at `code[open]` ("<"), counting nested
// angle brackets and ignoring the ">" of an arrow.
function pastGenerics(code, open) {
  let depth = 0;
  for (let index = open; index < code.length; index += 1) {
    const character = code[index];
    if (character === "<") depth += 1;
    else if (character === ">" && code[index - 1] !== "-") {
      depth -= 1;
      if (depth === 0) return index + 1;
    } else if (character === "{" || character === ";") return index;
  }
  return code.length;
}

// The offset of the first non-space character at or after `index`.
function skipSpace(code, index) {
  while (index < code.length && /\s/.test(code[index])) index += 1;
  return index;
}

function namesAny(text, family) {
  return [...family].find((name) => new RegExp(String.raw`(?<![\w])${name}(?![\w])`).test(text));
}

// Reads one Swift file: its type declarations (with body ranges and qualified names) and
// typealiases.
function readSwiftFile(root, file) {
  const text = readFileSync(file, "utf8");
  const code = codeOnly(text);
  const declarations = [];
  for (const match of code.matchAll(DECLARATION)) {
    const [whole, kind, name] = match;
    if (kind === "class" && NOT_TYPE_NAMES.has(name)) continue;
    let after = skipSpace(code, match.index + whole.length);
    if (code[after] === "<") after = pastGenerics(code, after);
    const open = code.slice(after).search(/[{;]/) + after;
    if (open < after || code[open] !== "{") continue;
    const clause = code.slice(after, open).trim();
    const inherits = clause.startsWith(":") ? clause.slice(1) : "";
    declarations.push({
      kind,
      name,
      // A type's conformances stop at its where clause; a protocol's where clause refines too.
      inherits: kind === "protocol" ? clause : inherits.split(/\bwhere\b/)[0],
      start: match.index,
      bodyStart: open,
      end: closing(code, open),
      line: lineOf(text, match.index),
    });
  }
  for (const declaration of declarations) {
    const outer = declarations
      .filter((other) => other !== declaration && other.bodyStart < declaration.start && declaration.start < other.end)
      .sort((a, b) => a.start - b.start);
    declaration.qualified = declaration.kind === "extension" ? declaration.name : [...outer.map((o) => o.name), declaration.name].join(".");
  }
  const aliases = [];
  for (const match of code.matchAll(TYPEALIAS_DECLARATION)) {
    let after = skipSpace(code, match.index + match[0].length);
    if (code[after] === "<") after = skipSpace(code, pastGenerics(code, after));
    if (code[after] !== "=") continue;
    const target = /^\s*([^\n;]*)/.exec(code.slice(after + 1))[1];
    aliases.push({ name: match[1], target, line: lineOf(text, match.index) });
  }
  return { file, relative: relativePath(root, file), text, code, declarations, aliases };
}

// The innermost declaration whose body holds `offset`.
function enclosing(source, offset) {
  return source.declarations
    .filter((declaration) => declaration.bodyStart < offset && offset < declaration.end)
    .sort((a, b) => b.bodyStart - a.bodyStart)[0];
}

// Each root protocol's family: the root, and every protocol refining a member and every
// typealias naming one, anywhere under src/ios.
function families(sources) {
  const result = new Map();
  for (const root of ROOTS) {
    const family = new Set([root]);
    for (let grew = true; grew; ) {
      grew = false;
      for (const source of sources) {
        for (const declaration of source.declarations) {
          if (declaration.kind === "protocol" && !family.has(declaration.name) && namesAny(declaration.inherits, family)) {
            family.add(declaration.name);
            grew = true;
          }
        }
        for (const alias of source.aliases) {
          if (!family.has(alias.name) && namesAny(alias.target, family)) {
            family.add(alias.name);
            grew = true;
          }
        }
      }
    }
    result.set(root, family);
  }
  return result;
}

// The kind (and token values) a `set` call's value argument shows: a Bool, Int, or Double
// literal, or a stored property of the event type whose declared type is Bool, Int, Double,
// or a token enum declared in the same file. Null when the argument does not show it.
function valueKind(argument, eventDeclarations, source, tokenFamily) {
  const value = argument.trim().replace(/^self\./, "");
  if (/^(true|false)$/.test(value)) return { kind: "bool", tokens: null };
  if (/^-?\d[\d_]*$/.test(value)) return { kind: "int", tokens: null };
  if (/^-?\d[\d_]*(\.\d[\d_]*)?([eE][-+]?\d+)?$/.test(value)) return { kind: "number", tokens: null };
  if (!/^\w+$/.test(value)) return null;
  for (const declaration of eventDeclarations) {
    const body = source.code.slice(declaration.bodyStart, declaration.end);
    const type = new RegExp(String.raw`\b(?:var|let)\s+${value}\s*:\s*([\w.]+)`).exec(body)?.[1];
    if (type === undefined) continue;
    if (type === "Bool") return { kind: "bool", tokens: null };
    if (type === "Int") return { kind: "int", tokens: null };
    if (type === "Double") return { kind: "number", tokens: null };
    const token = source.declarations.find(
      (other) => other.kind === "enum" && (other.qualified === type || other.qualified.endsWith(`.${type}`)) && namesAny(other.inherits, tokenFamily),
    );
    if (!token) return null;
    const tokens = new Set();
    const body2 = source.text.slice(token.bodyStart + 1, token.end - 1);
    const code2 = source.code.slice(token.bodyStart + 1, token.end - 1);
    for (const match of code2.matchAll(/\bcase\b([^\n;}]*)/g)) {
      const list = body2.slice(match.index + 4, match.index + match[0].length);
      for (const item of list.split(",")) {
        const parsed = /^\s*(\w+)\s*(?:=\s*"([^"]*)")?\s*$/.exec(item);
        if (parsed) tokens.add(parsed[2] ?? parsed[1]);
      }
    }
    return { kind: "token", tokens };
  }
  return null;
}

// Every Swift file under src/ios but hidden folders (such as .build, which holds dependency
// checkouts).
function swiftSources(root) {
  const files = [];
  const visit = (directory) => {
    if (!existsSync(directory)) return;
    for (const entry of readdirSync(directory, { withFileTypes: true }).sort((a, b) => (a.name < b.name ? -1 : 1))) {
      if (entry.name.startsWith(".")) continue;
      const full = path.join(directory, entry.name);
      if (entry.isDirectory()) visit(full);
      else if (entry.name.endsWith(".swift")) files.push(full);
    }
  };
  visit(path.join(root, "src", "ios"));
  return files.map((file) => readSwiftFile(root, file));
}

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

// Outside GrimoireEvents (its sources and its own tests), any declaration conforming to, any
// protocol refining, and any typealias naming a member of either family fails: free text
// could enter a payload through a type declared there.
function checkConformanceHomes(sources, family, problems) {
  const everything = new Set([...family.get("UsageEvent"), ...family.get("EventToken")]);
  // EventPayload's setters are the only way into a payload; an extension elsewhere could set
  // a key the event's own type never shows.
  const payload = family.get("EventPayload");
  for (const source of sources) {
    if (source.relative === PAYLOAD_HOME) continue;
    for (const declaration of source.declarations) {
      if (declaration.kind === "extension" && payload.has(declaration.name.split(".").at(-1))) {
        problems.push(
          `${source.relative}:${declaration.line}: ${declaration.name} extends EventPayload outside UsageEvent.swift; only UsageEvent.swift adds to EventPayload.`,
        );
      }
    }
  }
  for (const source of sources) {
    if (CONFORMANCE_HOMES.some((home) => source.relative.startsWith(`${home}/`))) continue;
    const found = [];
    for (const declaration of source.declarations) {
      const named = namesAny(declaration.inherits, everything);
      if (named === undefined) continue;
      found.push([declaration.line, declaration.name, declaration.kind === "protocol" ? `refines ${named}` : "conforms"]);
    }
    for (const alias of source.aliases) {
      const named = namesAny(alias.target, everything);
      if (named !== undefined) found.push([alias.line, alias.name, `names ${named}`]);
    }
    for (const [line, name, verb] of found) {
      problems.push(`${source.relative}:${line}: ${name} ${verb} outside GrimoireEvents/Sources; only GrimoireEvents declares events and tokens.`);
    }
  }
}

// Reads every event type under the GrimoireEvents sources: each type (struct, enum, class,
// actor, or one conforming through an extension) whose conformances name the UsageEvent
// family must declare one readable name with its // payload: comment, and the keys its
// payload sets (string literals, inside the type) must equal that comment.
function readCodeEvents(sources, family, problems) {
  const events = new Map();
  const eventFamily = family.get("UsageEvent");
  const tokenFamily = family.get("EventToken");
  const inSources = sources.filter((source) => source.relative.startsWith(`${EVENT_SOURCES}/`));
  for (const source of inSources) {
    const { relative, text, code } = source;
    const lines = text.split("\n");
    const codeLines = code.split("\n");
    // Event types in this file, by qualified name, with the declarations that make them up.
    const eventTypes = new Map();
    for (const declaration of source.declarations) {
      if (declaration.kind === "protocol" || namesAny(declaration.inherits, eventFamily) === undefined) continue;
      if (!eventTypes.has(declaration.qualified)) {
        eventTypes.set(declaration.qualified, { first: declaration, declarations: [], names: [] });
      }
    }
    for (const declaration of source.declarations) eventTypes.get(declaration.qualified)?.declarations.push(declaration);
    const eventOf = (offset) => {
      for (let declaration = enclosing(source, offset); declaration; declaration = enclosing(source, declaration.start)) {
        if (eventTypes.has(declaration.qualified)) return eventTypes.get(declaration.qualified);
      }
      return undefined;
    };

    let offset = 0;
    for (let index = 0; index < lines.length; index += 1) {
      const lineStart = offset;
      offset += lines[index].length + 1;
      const comment = PAYLOAD_COMMENT.exec(lines[index]);
      if (comment && !NAME_LINE.test(lines[index + 1] ?? "")) {
        problems.push(`${relative}:${index + 1}: a // payload: comment must be on the line above an event's name.`);
      }
      const name = NAME_LINE.exec(lines[index])?.[1];
      if (name === undefined || !NAME_CODE.test(codeLines[index])) continue;
      const location = `${relative}:${index + 1}`;
      const owner = eventOf(lineStart + lines[index].indexOf("static"));
      if (!owner) {
        problems.push(`${location}: an event name outside a UsageEvent type.`);
        continue;
      }
      owner.names.push(location);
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
      const event = { items, location, comment: `${relative}:${index}`, sets: new Map() };
      owner.event = event;
      events.set(name, event);
    }

    for (const [qualified, type] of eventTypes) {
      if (type.names.length === 0) {
        problems.push(
          `${relative}:${type.first.line}: ${qualified} declares no readable event name (\`static let name: EventName = "…"\` with a // payload: comment on the line above).`,
        );
      } else if (type.names.length > 1) {
        problems.push(`${relative}:${type.first.line}: ${qualified} declares more than one event name: ${type.names.join(", ")}.`);
      }
    }

    for (const call of code.matchAll(SET_CALL)) {
      const open = call.index + call[0].length - 1;
      if (SETTER.test(code.slice(open + 1))) continue;
      const location = `${relative}:${lineOf(text, call.index)}`;
      const owner = eventOf(call.index);
      if (!owner) {
        problems.push(`${location}: a payload key set outside an event type.`);
        continue;
      }
      const argumentsText = text.slice(open + 1, closing(code, open) - 1);
      const literal = /^\s*"([^"\\]*)"\s*,([\s\S]*)$/.exec(argumentsText);
      if (!literal) {
        problems.push(`${location}: a payload key that is not a string literal.`);
        continue;
      }
      if (!owner.event) continue;
      const [, key, value] = literal;
      owner.event.sets.set(key, { location, shown: valueKind(value, owner.declarations, source, tokenFamily) });
    }
  }
  for (const [name, event] of events) {
    const where = `its // payload: comment (${event.comment})`;
    for (const [key, set] of event.sets) {
      const declared = event.items.get(key);
      if (!declared) problems.push(`Event "${name}" key "${key}": set in code (${set.location}) but not in its // payload: comment.`);
      else if (set.shown && describeKind(set.shown) !== describeKind(declared)) {
        problems.push(`Event "${name}" key "${key}": ${describeKind(declared)} in ${where} but ${describeKind(set.shown)} in code (${set.location}).`);
      }
    }
    for (const key of event.items.keys()) {
      if (!event.sets.has(key)) problems.push(`Event "${name}" key "${key}": in ${where} but never set in code.`);
    }
  }
  return events;
}

function describeKind(item) {
  return item.kind === "token" ? `token values ${[...item.tokens].sort().join(", ")}` : item.kind;
}

// Answers a list of problems, one line each; empty when the contract holds.
function checkEventContract(root) {
  const problems = [];
  const rows = [];
  for (const [file, isMain] of specFiles(root)) readSpecTables(root, file, isMain, rows, problems);
  const sources = swiftSources(root);
  const family = families(sources);
  const code = readCodeEvents(sources, family, problems);
  checkConformanceHomes(sources, family, problems);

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

// A Swift file declaring one event struct per [StructName, event, payload comment], whose
// payload sets each key the comment names (a token from a value whose kind the check does
// not read), all on one line so line numbers do not depend on the payload.
function swift(events) {
  const literals = { int: "1", number: "1.5", bool: "true" };
  return events
    .map(([structName, event, payload]) => {
      const sets = [...payload.matchAll(/`([^`]*)` (int|number|bool|token)/g)]
        .map(([, key, kind]) => `payload.set("${key}", ${literals[kind] ?? "Token.first"}); `)
        .join("");
      return `public struct ${structName}: UsageEvent {\n    // payload: ${payload}\n    public static let name: EventName = "${event}"\n    public var payload: EventPayload { var payload = EventPayload(); ${sets}return payload }\n}\n`;
    })
    .join("\n");
}

// Compares problem lists in any order.
function sameProblems(actual, expected) {
  assert.deepEqual([...actual].sort(), [...expected].sort());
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
        problems.includes(
          `${SOURCES}/AppEvents.swift:1: AppOpened declares no readable event name (\`static let name: EventName = "…"\` with a // payload: comment on the line above).`,
        ),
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
        `src/ios/Grimoire/Shell/Attributed.swift:3: Marked conforms ${outside}`,
        `src/ios/Grimoire/Shell/Protocols.swift:1: FreeToken refines EventToken ${outside}`,
        `src/ios/Grimoire/Shell/Protocols.swift:3: LaterEvent refines UsageEvent ${outside}`,
      ]);
    });
  });

  test("a conformance with any modifier or a comment before its colon outside GrimoireEvents fails", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([OPENED]),
      [MAIN_SPEC]: spec([OPENED.slice(1)]),
      "src/ios/Grimoire/Shell/LeakA.swift": "nonisolated struct LeakA: UsageEvent {}\n",
      "src/ios/Grimoire/Shell/LeakB.swift": "struct LeakB /* c */ : UsageEvent {}\n",
      "src/ios/Grimoire/Shell/LeakD.swift": "@frozen nonisolated(unsafe) public final class LeakD:\n    // a note\n    UsageEvent {}\n",
      "src/ios/Grimoire/Shell/Quiet.swift":
        '// struct Commented: UsageEvent {}\n/* enum Block: EventToken { /* nested */ } */\nlet text = "struct InString: UsageEvent {"\n',
    };
    withTree(files, (problems) => {
      const outside = "conforms outside GrimoireEvents/Sources; only GrimoireEvents declares events and tokens.";
      sameProblems(problems, [
        `src/ios/Grimoire/Shell/LeakA.swift:1: LeakA ${outside}`,
        `src/ios/Grimoire/Shell/LeakB.swift:1: LeakB ${outside}`,
        `src/ios/Grimoire/Shell/LeakD.swift:1: LeakD ${outside}`,
      ]);
    });
  });

  test("a conformance through an app-declared alias or refining protocol outside GrimoireEvents fails", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([OPENED]),
      [MAIN_SPEC]: spec([OPENED.slice(1)]),
      "src/ios/Grimoire/Shell/Chain.swift":
        "typealias First = UsageEvent\ntypealias Second = First\nstruct Chained: Second {}\n",
    };
    withTree(files, (problems) => {
      const outside = "outside GrimoireEvents/Sources; only GrimoireEvents declares events and tokens.";
      sameProblems(problems, [
        `src/ios/Grimoire/Shell/Chain.swift:1: First names UsageEvent ${outside}`,
        `src/ios/Grimoire/Shell/Chain.swift:2: Second names First ${outside}`,
        `src/ios/Grimoire/Shell/Chain.swift:3: Chained conforms ${outside}`,
      ]);
    });
  });

  test("an event type of any kind inside GrimoireEvents needs a readable name, a payload comment, and a spec row", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: swift([OPENED]),
      [`${SOURCES}/Leaks.swift`]: [
        "public enum LeakC: UsageEvent {",
        "    public static var name: EventName { \"leak_c\" }",
        "    public var payload: EventPayload { EventPayload() }",
        "}",
        "",
        "public typealias Event = UsageEvent",
        "public protocol AppEvent: Event {}",
        "public actor LeakE: AppEvent {}",
        "",
        "public struct LeakF {}",
        "extension LeakF: UsageEvent {}",
        "",
      ].join("\n"),
      [MAIN_SPEC]: spec([OPENED.slice(1)]),
    };
    withTree(files, (problems) => {
      const missing = 'declares no readable event name (`static let name: EventName = "…"` with a // payload: comment on the line above).';
      sameProblems(problems, [
        `${SOURCES}/Leaks.swift:1: LeakC ${missing}`,
        `${SOURCES}/Leaks.swift:11: LeakF ${missing}`,
        `${SOURCES}/Leaks.swift:8: LeakE ${missing}`,
      ]);
    });
  });

  test("an enum, a class, or an extension conformance inside GrimoireEvents is held to its spec row", () => {
    const files = {
      [`${SOURCES}/AppEvents.swift`]: [
        "public enum Opened: UsageEvent {",
        "    // payload: none",
        '    public static let name: EventName = "app_opened"',
        "    public var payload: EventPayload { EventPayload() }",
        "}",
        "",
        "public struct Later {",
        "    // payload: none",
        '    public static let name: EventName = "later_thing"',
        "    public var payload: EventPayload { EventPayload() }",
        "}",
        "extension Later: UsageEvent {}",
        "",
      ].join("\n"),
      [MAIN_SPEC]: spec([OPENED.slice(1)]),
    };
    withTree(files, (problems) => {
      sameProblems(problems, [
        `Event "app_opened" key "cold_start": in ${MAIN_SPEC}:8 but not in code (${SOURCES}/AppEvents.swift:3).`,
        `Event "app_opened" key "new_session": in ${MAIN_SPEC}:8 but not in code (${SOURCES}/AppEvents.swift:3).`,
        `Event "later_thing" (${SOURCES}/AppEvents.swift:9) appears in no main spec and no active change.`,
      ]);
    });
  });

  test("an event name declared outside an event type fails", () => {
    const text = [
      "public struct Decoy {",
      "    // payload: `cold_start` bool; `new_session` bool",
      '    public static let name: EventName = "app_opened"',
      "}",
      "",
      "public struct Hidden: UsageEvent {",
      "    /*",
      "    // payload: none",
      '    public static let name: EventName = "hidden"',
      "    */",
      "    public var payload: EventPayload { EventPayload() }",
      "}",
      "",
    ].join("\n");
    withTree({ [`${SOURCES}/AppEvents.swift`]: text, [MAIN_SPEC]: spec([OPENED.slice(1)]) }, (problems) => {
      sameProblems(problems, [
        `${SOURCES}/AppEvents.swift:3: an event name outside a UsageEvent type.`,
        `${SOURCES}/AppEvents.swift:6: Hidden declares no readable event name (\`static let name: EventName = "…"\` with a // payload: comment on the line above).`,
        `Event "app_opened" (${MAIN_SPEC}:8) is in a main spec but missing from code.`,
      ]);
    });
  });

  test("the keys an event sets must equal its payload comment", () => {
    const text = [
      "public struct Probe: UsageEvent {",
      "    // payload: `ok` bool",
      '    public static let name: EventName = "probe"',
      "    public var payload: EventPayload {",
      "        var payload = EventPayload()",
      '        payload.set("lightning_bolt", true)',
      "        return payload",
      "    }",
      "}",
      "",
    ].join("\n");
    withTree({ [`${SOURCES}/Probe.swift`]: text, [MAIN_SPEC]: spec([["probe", "`ok` bool"]]) }, (problems) => {
      sameProblems(problems, [
        `Event "probe" key "lightning_bolt": set in code (${SOURCES}/Probe.swift:6) but not in its // payload: comment.`,
        `Event "probe" key "ok": in its // payload: comment (${SOURCES}/Probe.swift:2) but never set in code.`,
      ]);
    });
  });

  test("the kind and token values an event sets must equal its payload comment", () => {
    const text = [
      "public struct Probe: UsageEvent {",
      "    // payload: `count` int; `ratio` number; `flag` bool; `kind` token: `a`, `b`; `other` int",
      '    public static let name: EventName = "probe"',
      '    public enum Kind: String, EventToken { case a, bee = "c" }',
      "    public var count: Double",
      "    public let kind: Kind",
      "    public var payload: EventPayload {",
      "        var payload = EventPayload()",
      '        payload.set("count", count)',
      '        payload.set("ratio", 2)',
      '        payload.set("flag", 1.5)',
      '        payload.set("kind", self.kind)',
      '        payload.set("other", Self.compute())',
      "        return payload",
      "    }",
      "    static func compute() -> Int { 1 }",
      "}",
      "",
    ].join("\n");
    const row = "`count` int; `ratio` number; `flag` bool; `kind` token: `a`, `b`; `other` int";
    withTree({ [`${SOURCES}/Probe.swift`]: text, [MAIN_SPEC]: spec([["probe", row]]) }, (problems) => {
      sameProblems(problems, [
        `Event "probe" key "count": int in its // payload: comment (${SOURCES}/Probe.swift:2) but number in code (${SOURCES}/Probe.swift:9).`,
        `Event "probe" key "flag": bool in its // payload: comment (${SOURCES}/Probe.swift:2) but number in code (${SOURCES}/Probe.swift:11).`,
        `Event "probe" key "kind": token values a, b in its // payload: comment (${SOURCES}/Probe.swift:2) but token values a, c in code (${SOURCES}/Probe.swift:12).`,
        `Event "probe" key "ratio": number in its // payload: comment (${SOURCES}/Probe.swift:2) but int in code (${SOURCES}/Probe.swift:10).`,
      ]);
    });
  });

  test("a payload key that is not a literal, or is set outside an event type, fails", () => {
    const text = [
      "public struct Probe: UsageEvent {",
      "    // payload: `ok` bool",
      '    public static let name: EventName = "probe"',
      '    static let key = "ok"',
      "    public var payload: EventPayload {",
      "        var payload = EventPayload()",
      "        payload.set(Self.key, true)",
      '        payload.set("o\\(1)k", true)',
      "        return payload",
      "    }",
      "}",
      "",
      "func helper(_ payload: inout EventPayload) {",
      '    payload.set("ok", true)',
      "}",
      "",
    ].join("\n");
    withTree({ [`${SOURCES}/Probe.swift`]: text, [MAIN_SPEC]: spec([["probe", "`ok` bool"]]) }, (problems) => {
      sameProblems(problems, [
        `${SOURCES}/Probe.swift:14: a payload key set outside an event type.`,
        `${SOURCES}/Probe.swift:7: a payload key that is not a string literal.`,
        `${SOURCES}/Probe.swift:8: a payload key that is not a string literal.`,
        `Event "probe" key "ok": in its // payload: comment (${SOURCES}/Probe.swift:2) but never set in code.`,
      ]);
    });
  });

  test("a conformance behind a nested generic parameter is still read", () => {
    const generic = [
      "public struct Holder<T: Collection<Int>>: UsageEvent {",
      "    // payload: `ok` bool",
      '    public static let name: EventName = "holder"',
      "    public var payload: EventPayload {",
      "        var payload = EventPayload()",
      '        payload.set("ok", true)',
      "        return payload",
      "    }",
      "}",
      "",
    ].join("\n");
    const files = {
      [`${SOURCES}/Holder.swift`]: generic,
      [MAIN_SPEC]: spec([["holder", "`ok` bool"]]),
      "src/ios/Grimoire/Shell/LeakF.swift": "struct LeakF<T: Collection<Int>>: UsageEvent {}\n",
      "src/ios/Grimoire/Shell/LeakG.swift":
        "struct LeakG<\n    T: Collection<Array<Int>>,\n    U: Equatable\n>:\n    UsageEvent where U: Hashable {}\n",
      "src/ios/Grimoire/Shell/LeakH.swift": "typealias Alias<T: Collection<Int>> = UsageEvent\n",
    };
    withTree(files, (problems) => {
      const outside = "outside GrimoireEvents/Sources; only GrimoireEvents declares events and tokens.";
      sameProblems(problems, [
        `src/ios/Grimoire/Shell/LeakF.swift:1: LeakF conforms ${outside}`,
        `src/ios/Grimoire/Shell/LeakG.swift:1: LeakG conforms ${outside}`,
        `src/ios/Grimoire/Shell/LeakH.swift:1: Alias names UsageEvent ${outside}`,
      ]);
    });
  });

  test("a key set through an EventPayload extension or a bare set call fails", () => {
    const text = [
      "extension EventPayload {",
      '    mutating func sneak() { set("lightning_bolt", true) }',
      "}",
      "public struct Probe: UsageEvent {",
      "    // payload: `ok` bool",
      '    public static let name: EventName = "probe"',
      "    public var payload: EventPayload {",
      "        var payload = EventPayload()",
      '        payload.set("ok", true)',
      "        payload.sneak()",
      "        return payload",
      "    }",
      "}",
      "public struct Other: UsageEvent {",
      "    // payload: `ok` bool",
      '    public static let name: EventName = "other"',
      "    public var level: Int { get { 1 } set(newValue) {} }",
      "    public var payload: EventPayload {",
      "        var payload = EventPayload()",
      "        func set(_ key: String, _ value: Bool) { payload.set(key, value) }",
      '        payload.set("ok", true)',
      '        set("extra", true)',
      "        return payload",
      "    }",
      "}",
      "",
    ].join("\n");
    const files = {
      [`${SOURCES}/Probe.swift`]: text,
      [MAIN_SPEC]: spec([["probe", "`ok` bool"], ["other", "`ok` bool"]]),
      "src/ios/Grimoire/Shell/Bag.swift": "typealias Bag = EventPayload\nextension Bag {}\n",
    };
    withTree(files, (problems) => {
      const extended = "extends EventPayload outside UsageEvent.swift; only UsageEvent.swift adds to EventPayload.";
      sameProblems(problems, [
        `${SOURCES}/Probe.swift:1: EventPayload ${extended}`,
        `${SOURCES}/Probe.swift:2: a payload key set outside an event type.`,
        `${SOURCES}/Probe.swift:20: a payload key that is not a string literal.`,
        `Event "other" key "extra": set in code (${SOURCES}/Probe.swift:22) but not in its // payload: comment.`,
        `src/ios/Grimoire/Shell/Bag.swift:2: Bag ${extended}`,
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
