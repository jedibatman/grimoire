// `pnpm ios:catalog`: builds the iPhone app's bundled catalog (design, Decisions 5 and 6)
// from the seed bundle. It writes `catalog.sqlite` and `catalog-manifest.json` to the
// output folder, from the schema file GrimoireData bundles, with Node's own SQLite and
// no other dependency. Same seed bytes, schema, builder version, and SQLite version give
// the same bytes: no clock, random value, map order, or locale reaches either file.
// When the existing manifest matches every input and the catalog's hash, it writes
// nothing. Exit codes: 0 built or up to date; 1 a seed or count error, which leaves any
// existing catalog and manifest unchanged; 2 bad arguments.
import { createHash } from "node:crypto";
import { createReadStream, existsSync, mkdirSync, readdirSync, readFileSync, realpathSync, renameSync, rmSync, statSync, writeFileSync } from "node:fs";
import path from "node:path";
import { DatabaseSync } from "node:sqlite";
import { fileURLToPath } from "node:url";
import { createGunzip } from "node:zlib";

export const BUILDER_VERSION = 1;
export const SCHEMA_VERSION = 1;
export const MANIFEST_FORMAT = "grimoire-ios-catalog";
export const UP_TO_DATE = "Catalog is up to date.";
export const USAGE = "Usage: node scripts/ios/build-catalog.mjs [--seed <dir>] [--out <dir>] [--force]";

const REPOSITORY_ROOT = fileURLToPath(new URL("../..", import.meta.url));
const SCHEMA_FILE = path.join(REPOSITORY_ROOT, "src/ios/Packages/GrimoireData/Sources/GrimoireData/Resources/catalog-schema.sql");
const DEFAULT_SEED = path.join(REPOSITORY_ROOT, "src/catalog-seed/mtg");
const DEFAULT_OUT = path.join(REPOSITORY_ROOT, "src/ios/Build");
const CATALOG_FILE = "catalog.sqlite";
const MANIFEST_FILE = "catalog-manifest.json";
const SEED_FILES = {
  cards: "default_cards_seed.json.gz",
  sets: "sets_seed.json",
  symbology: "symbology_seed.json",
  manifest: "default_cards_seed_manifest.json",
};

const LEGALITY_LETTERS = { legal: "L", not_legal: "N", restricted: "R", banned: "B" };
const COLOR_ORDER = "WUBRG";
const SQLITE_SIDECARS = ["-journal", "-wal", "-shm"];
const PRICE_KEYS = ["usd", "usd_foil", "usd_etched", "eur", "eur_foil", "tix"];

// A problem with the seed or its counts: exit 1.
export class SeedError extends Error {}

// A problem with the command line: exit 2.
class UsageError extends Error {}

// ── Splitting the cards array ───────────────────────────────────────────────────────
// The cards file is one JSON array on one line, longer than V8's longest string, so it
// is split into its elements as bytes. `{`, `}`, `[`, `]`, `"`, and `\` are ASCII and
// never occur inside a UTF-8 multibyte sequence, so a byte scanner that tracks strings,
// escapes, and depth finds each element's end without decoding.

const QUOTE = 0x22;
const BACKSLASH = 0x5c;
const COMMA = 0x2c;
const OPEN_BRACE = 0x7b;
const CLOSE_BRACE = 0x7d;
const OPEN_BRACKET = 0x5b;
const CLOSE_BRACKET = 0x5d;

function isWhitespace(byte) {
  return byte === 0x20 || byte === 0x0a || byte === 0x0d || byte === 0x09;
}

export class ArrayElementSplitter {
  // before the array; inside it expecting an element, a comma, or either an element or
  // the close (just after `[`); or after it
  #state = "before";
  #depth = 0; // nesting inside the current element; 0 between elements
  #inString = false;
  #escaped = false;
  #pieces = []; // the current element's bytes from earlier chunks

  // Answers the elements that end in this chunk, each as one Buffer.
  push(chunk) {
    const elements = [];
    let start = this.#depth > 0 ? 0 : -1;
    for (let index = 0; index < chunk.length; index += 1) {
      const byte = chunk[index];
      if (this.#depth > 0) {
        if (this.#inString) {
          if (this.#escaped) this.#escaped = false;
          else if (byte === BACKSLASH) this.#escaped = true;
          else if (byte === QUOTE) this.#inString = false;
        } else if (byte === QUOTE) {
          this.#inString = true;
        } else if (byte === OPEN_BRACE || byte === OPEN_BRACKET) {
          this.#depth += 1;
        } else if (byte === CLOSE_BRACE || byte === CLOSE_BRACKET) {
          this.#depth -= 1;
          if (this.#depth === 0) {
            this.#pieces.push(chunk.subarray(start, index + 1));
            elements.push(this.#pieces.length === 1 ? this.#pieces[0] : Buffer.concat(this.#pieces));
            this.#pieces = [];
            start = -1;
          }
        }
        continue;
      }
      if (isWhitespace(byte)) continue;
      if (this.#state === "before") {
        if (byte !== OPEN_BRACKET) throw new SeedError("The cards file is not a JSON array.");
        this.#state = "opened";
      } else if (this.#state === "after") {
        throw new SeedError("The cards file has text after the array.");
      } else if (byte === OPEN_BRACE) {
        if (this.#state === "comma") throw new SeedError("The cards file is missing a comma between elements.");
        this.#depth = 1;
        start = index;
        this.#state = "comma";
      } else if (byte === CLOSE_BRACKET) {
        if (this.#state === "element") throw new SeedError("The cards file has a comma before the array's end.");
        this.#state = "after";
      } else if (byte === COMMA) {
        if (this.#state !== "comma") throw new SeedError("The cards file has a comma without an element before it.");
        this.#state = "element";
      } else {
        throw new SeedError("The cards file has an element that is not a JSON object.");
      }
    }
    if (this.#depth > 0) this.#pieces.push(chunk.subarray(start));
    return elements;
  }

  finish() {
    if (this.#state !== "after") throw new SeedError("The cards file ends before its array closes.");
  }
}

async function* cardElements(file) {
  const source = createReadStream(file);
  const gunzip = createGunzip();
  source.on("error", (error) => gunzip.destroy(error));
  source.pipe(gunzip);
  const splitter = new ArrayElementSplitter();
  for await (const chunk of gunzip) yield* splitter.push(chunk);
  splitter.finish();
}

// ── Ordering ────────────────────────────────────────────────────────────────────────

// Code-point order. JavaScript compares UTF-16 code units, which puts U+E000–U+FFFF
// after the surrogates; mapping each unit fixes that without decoding.
export function compareCodePoints(left, right) {
  const length = Math.min(left.length, right.length);
  for (let index = 0; index < length; index += 1) {
    const a = left.charCodeAt(index);
    const b = right.charCodeAt(index);
    if (a !== b) return codePointRank(a) - codePointRank(b);
  }
  return left.length - right.length;
}

function codePointRank(unit) {
  if (unit >= 0xd800 && unit <= 0xdfff) return unit + 0x2000;
  if (unit >= 0xe000) return unit - 0x800;
  return unit;
}

// ── Reading one card ────────────────────────────────────────────────────────────────

function nonEmptyText(value) {
  return typeof value === "string" && value !== "" ? value : null;
}

function text(value) {
  return typeof value === "string" ? value : null;
}

function number(value) {
  return typeof value === "number" && Number.isFinite(value) ? value : null;
}

function flag(value) {
  return value === true ? 1 : 0;
}

// The `catalog-management` "Full Default-Cards Dataset Selection" Oracle id: the top-level
// one, or for a `reversible_card` the one every face shares.
export function oracleIdOf(card) {
  const topLevel = nonEmptyText(card.oracle_id);
  if (topLevel) return topLevel;
  if (card.layout !== "reversible_card" || !Array.isArray(card.card_faces) || card.card_faces.length === 0) return null;
  let shared = null;
  for (const face of card.card_faces) {
    const faceId = face !== null && typeof face === "object" ? nonEmptyText(face.oracle_id) : null;
    if (!faceId || (shared !== null && faceId !== shared)) return null;
    shared = faceId;
  }
  return shared;
}

// Whether the row has every identity field the selection rule needs.
export function isKept(card) {
  return Boolean(
    nonEmptyText(card.id) && oracleIdOf(card) && nonEmptyText(card.name) && nonEmptyText(card.set) && nonEmptyText(card.collector_number),
  );
}

function faces(card) {
  return Array.isArray(card.card_faces) ? card.card_faces.filter((face) => face !== null && typeof face === "object") : [];
}

function colorLetters(letters, label) {
  const unique = [...new Set(letters)];
  for (const letter of unique) {
    if (!COLOR_ORDER.includes(letter)) throw new SeedError(`${label} has the unknown colour ${JSON.stringify(letter)}.`);
  }
  return unique.sort((a, b) => COLOR_ORDER.indexOf(a) - COLOR_ORDER.indexOf(b)).join("");
}

// The card's colours; a multi-face card without top-level colours takes every face's.
function cardColors(card, label) {
  if (Array.isArray(card.colors)) return colorLetters(card.colors, label);
  return colorLetters(faces(card).flatMap((face) => (Array.isArray(face.colors) ? face.colors : [])), label);
}

// The top-level value, or the faces' values joined with a newline when there is none.
function searchText(card, key) {
  const topLevel = text(card[key]);
  if (topLevel !== null) return topLevel;
  const values = faces(card).map((face) => text(face[key])).filter((value) => value !== null);
  return values.length > 0 ? values.join("\n") : null;
}

function finishAvailable(card, finish) {
  return Array.isArray(card.finishes) && card.finishes.includes(finish) ? 1 : flag(card[finish]);
}

function price(card, key, label) {
  const value = card.prices?.[key];
  if (value === undefined || value === null || value === "") return null;
  if (typeof value !== "string") throw new SeedError(`${label} has a ${key} price that is not text.`);
  return value;
}

function legalities(card, label) {
  const source = card.legalities;
  if (source === null || typeof source !== "object" || Array.isArray(source)) {
    throw new SeedError(`${label} has no legalities object.`);
  }
  for (const [format, status] of Object.entries(source)) {
    if (!Object.hasOwn(LEGALITY_LETTERS, status)) {
      throw new SeedError(`${label} has the unknown legality status ${JSON.stringify(status)} for ${format}.`);
    }
  }
  return source;
}

// The Oracle-level fields, read from the print that supplies them.
function oracleFields(card, printId, label) {
  return {
    printId,
    reversible: card.layout === "reversible_card",
    name: card.name,
    layout: text(card.layout),
    manaCost: text(card.mana_cost),
    manaValue: number(card.cmc),
    typeLine: text(card.type_line),
    oracleText: text(card.oracle_text),
    power: text(card.power),
    toughness: text(card.toughness),
    loyalty: text(card.loyalty),
    defense: text(card.defense),
    colors: cardColors(card, label),
    colorIdentity: colorLetters(Array.isArray(card.color_identity) ? card.color_identity : [], label),
    keywords: JSON.stringify(Array.isArray(card.keywords) ? card.keywords : []),
    legalities: legalities(card, label),
    reserved: flag(card.reserved),
    faces: faces(card).map((face, index) => [
      index,
      text(face.name),
      text(face.mana_cost),
      text(face.type_line),
      text(face.oracle_text),
      text(face.power),
      text(face.toughness),
      text(face.loyalty),
      text(face.defense),
    ]),
    searchTypeLine: searchText(card, "type_line"),
    searchOracleText: searchText(card, "oracle_text"),
  };
}

// One `prints` row, with the Oracle id in place of `oracle_key` until keys are assigned.
function printRow(card, printId, oracleId, label) {
  const cardFaces = faces(card);
  return [
    printId,
    oracleId,
    card.name,
    card.set,
    card.collector_number,
    text(card.lang),
    text(card.released_at),
    text(card.rarity),
    text(card.layout),
    text(card.artist),
    finishAvailable(card, "nonfoil"),
    finishAvailable(card, "foil"),
    finishAvailable(card, "etched"),
    flag(card.promo),
    flag(card.digital),
    flag(card.full_art),
    text(card.frame),
    text(card.border_color),
    ...PRICE_KEYS.map((key) => price(card, key, label)),
    text(card.image_status),
    text(card.image_uris?.normal) ?? text(cardFaces[0]?.image_uris?.normal),
    text(cardFaces[1]?.image_uris?.normal),
  ];
}

// The print that supplies an Oracle card's fields: the smallest id among its prints that
// are not `reversible_card` (whose faces hold the text the card's top level lacks), or the
// smallest id overall when every print is one. The web ranks reversible prints last too.
function suppliesOracleBefore(candidate, current) {
  if (candidate.reversible !== current.reversible) return current.reversible;
  return compareCodePoints(candidate.printId, current.printId) < 0;
}

async function readCards(file) {
  const prints = [];
  const oracles = new Map();
  let index = 0;
  try {
    for await (const element of cardElements(file)) {
      const label = `Card element ${index}`;
      index += 1;
      let card;
      try {
        card = JSON.parse(element.toString("utf8"));
      } catch (error) {
        throw new SeedError(`${label} is not valid JSON: ${error.message}`);
      }
      if (!isKept(card)) continue;
      legalities(card, label);
      cardColors(card, label);
      colorLetters(Array.isArray(card.color_identity) ? card.color_identity : [], label);
      const printId = card.id.toLowerCase();
      const oracleId = oracleIdOf(card).toLowerCase();
      prints.push(printRow(card, printId, oracleId, label));
      const oracle = oracles.get(oracleId);
      if (!oracle) {
        oracles.set(oracleId, { fields: oracleFields(card, printId, label), printCount: 1 });
      } else {
        oracle.printCount += 1;
        const candidate = oracleFields(card, printId, label);
        if (suppliesOracleBefore(candidate, oracle.fields)) oracle.fields = candidate;
      }
    }
  } catch (error) {
    if (error instanceof SeedError) throw error;
    throw new SeedError(`Could not read ${SEED_FILES.cards}: ${error.message}`);
  }
  return { prints, oracles };
}

// ── Inputs and the manifest ─────────────────────────────────────────────────────────

async function fileSha256(file) {
  const hash = createHash("sha256");
  for await (const chunk of createReadStream(file)) hash.update(chunk);
  return hash.digest("hex");
}

function readJson(file, label) {
  try {
    return JSON.parse(readFileSync(file, "utf8"));
  } catch (error) {
    throw new SeedError(`Could not read ${label}: ${error.message}`);
  }
}

function isObject(value) {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}

function readJsonObject(file, label) {
  const value = readJson(file, label);
  if (!isObject(value)) throw new SeedError(`${label} is not a JSON object.`);
  return value;
}

function readJsonArray(file, label) {
  const value = readJson(file, label);
  if (!Array.isArray(value)) throw new SeedError(`${label} is not a JSON array.`);
  return value;
}

async function readInputs(seedDirectory) {
  const files = Object.fromEntries(Object.entries(SEED_FILES).map(([key, name]) => [key, path.join(seedDirectory, name)]));
  for (const [key, file] of Object.entries(files)) {
    if (!existsSync(file)) throw new SeedError(`The seed bundle has no ${SEED_FILES[key]} in ${seedDirectory}.`);
  }
  if (!existsSync(SCHEMA_FILE)) throw new SeedError(`The schema file is missing: ${SCHEMA_FILE}`);
  const hashes = {};
  for (const [key, file] of Object.entries(files)) hashes[key] = await fileSha256(file);
  const schema = readFileSync(SCHEMA_FILE, "utf8");
  return {
    files,
    hashes,
    schema,
    schemaSha256: createHash("sha256").update(readFileSync(SCHEMA_FILE)).digest("hex"),
    seedManifest: readJsonObject(files.manifest, SEED_FILES.manifest),
  };
}

function sqliteVersion() {
  const database = new DatabaseSync(":memory:");
  try {
    return database.prepare("SELECT sqlite_version() AS version").get().version;
  } finally {
    database.close();
  }
}

function sortKeys(value) {
  if (Array.isArray(value)) return value.map(sortKeys);
  if (value === null || typeof value !== "object") return value;
  return Object.fromEntries(
    Object.keys(value)
      .sort(compareCodePoints)
      .map((key) => [key, sortKeys(value[key])]),
  );
}

function manifestText(manifest) {
  return `${JSON.stringify(sortKeys(manifest), null, 2)}\n`;
}

function seedSection(inputs) {
  return {
    cards_sha256: inputs.hashes.cards,
    generated_at: String(inputs.seedManifest.generated_at ?? ""),
    manifest_sha256: inputs.hashes.manifest,
    sets_sha256: inputs.hashes.sets,
    source_updated_at: String(inputs.seedManifest.source_updated_at ?? ""),
    symbology_sha256: inputs.hashes.symbology,
  };
}

// Whether the existing output was built from these inputs and is unedited.
async function isUpToDate(outDirectory, inputs, version) {
  const catalog = path.join(outDirectory, CATALOG_FILE);
  const manifestFile = path.join(outDirectory, MANIFEST_FILE);
  if (!existsSync(catalog) || !existsSync(manifestFile)) return false;
  let manifest;
  try {
    manifest = JSON.parse(readFileSync(manifestFile, "utf8"));
  } catch {
    return false;
  }
  if (!isObject(manifest)) return false;
  const seed = isObject(manifest.seed) ? manifest.seed : {};
  return (
    manifest.format === MANIFEST_FORMAT &&
    manifest.schema_version === SCHEMA_VERSION &&
    manifest.builder_version === BUILDER_VERSION &&
    manifest.sqlite_version === version &&
    manifest.schema_sha256 === inputs.schemaSha256 &&
    seed.cards_sha256 === inputs.hashes.cards &&
    seed.sets_sha256 === inputs.hashes.sets &&
    seed.symbology_sha256 === inputs.hashes.symbology &&
    seed.manifest_sha256 === inputs.hashes.manifest &&
    manifest.catalog_sha256 === (await fileSha256(catalog))
  );
}

// ── Building ────────────────────────────────────────────────────────────────────────

function checkCounts(seedManifest, counts) {
  const problems = [];
  for (const [key, actual] of Object.entries(counts)) {
    const expected = seedManifest[key];
    if (expected !== actual) problems.push(`${key} is ${JSON.stringify(expected ?? null)} in ${SEED_FILES.manifest}, but the seed gives ${actual}`);
  }
  if (problems.length > 0) throw new SeedError(`The seed does not match its manifest: ${problems.join("; ")}.`);
}

function legalityFormats(oracles) {
  const formats = new Set();
  for (const { fields } of oracles) for (const format of Object.keys(fields.legalities)) formats.add(format);
  return [...formats].sort(compareCodePoints);
}

function legalityLetters(fields, formats, label) {
  return formats
    .map((format) => {
      const status = fields.legalities[format];
      if (status === undefined) throw new SeedError(`${label} has no legality for ${format}.`);
      return LEGALITY_LETTERS[status];
    })
    .join("");
}

function insertAll(database, statement, rows) {
  const prepared = database.prepare(statement);
  for (const row of rows) prepared.run(...row);
}

function writeCatalog(file, inputs, data) {
  const database = new DatabaseSync(file);
  try {
    database.exec("PRAGMA page_size = 4096; PRAGMA journal_mode = DELETE; PRAGMA foreign_keys = ON;");
    database.exec(inputs.schema);
    database.exec("BEGIN");
    insertAll(
      database,
      "INSERT INTO sets (code, name, set_type, released_at, parent_set_code, card_count, digital, icon_svg_uri) VALUES (?, ?, ?, ?, ?, ?, ?, ?)",
      data.sets,
    );
    insertAll(
      database,
      `INSERT INTO oracle_cards (key, id, name, layout, mana_cost, mana_value, type_line, oracle_text, power, toughness, loyalty,
         defense, colors, color_identity, keywords, legalities, reserved, print_count)
       VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)`,
      data.oracleRows,
    );
    insertAll(
      database,
      `INSERT INTO oracle_faces (oracle_key, face_index, name, mana_cost, type_line, oracle_text, power, toughness, loyalty, defense)
       VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)`,
      data.faceRows,
    );
    insertAll(
      database,
      `INSERT INTO prints (id, oracle_key, name, set_code, collector_number, lang, released_at, rarity, layout, artist,
         has_nonfoil, has_foil, has_etched, promo, digital, full_art, frame, border_color,
         price_usd, price_usd_foil, price_usd_etched, price_eur, price_eur_foil, price_tix, image_status, image_front, image_back)
       VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)`,
      data.printRows,
    );
    insertAll(database, "INSERT INTO symbols (symbol, english, svg_uri, represents_mana, mana_value) VALUES (?, ?, ?, ?, ?)", data.symbols);
    insertAll(database, "INSERT INTO oracle_search (rowid, name, type_line, oracle_text) VALUES (?, ?, ?, ?)", data.searchRows);
    database.exec("INSERT INTO oracle_search (oracle_search) VALUES ('optimize')");
    const count = (table) => database.prepare(`SELECT count(*) AS n FROM ${table}`).get().n;
    const counts = {
      oracle_count: count("oracle_cards"),
      print_count: count("prints"),
      set_count: count("sets"),
      symbol_count: count("symbols"),
    };
    const catalogInfo = {
      builder_version: String(BUILDER_VERSION),
      legality_formats: data.formats.join(","),
      ...Object.fromEntries(Object.entries(counts).map(([key, value]) => [key, String(value)])),
      schema_version: String(SCHEMA_VERSION),
      seed_generated_at: String(inputs.seedManifest.generated_at ?? ""),
      seed_manifest_sha256: inputs.hashes.manifest,
      seed_source_updated_at: String(inputs.seedManifest.source_updated_at ?? ""),
    };
    insertAll(
      database,
      "INSERT INTO catalog_info (key, value) VALUES (?, ?)",
      Object.keys(catalogInfo)
        .sort(compareCodePoints)
        .map((key) => [key, catalogInfo[key]]),
    );
    database.exec(`PRAGMA user_version = ${SCHEMA_VERSION}`);
    database.exec("COMMIT");
    database.exec("VACUUM");
    return counts;
  } finally {
    database.close();
  }
}

// Turns the parsed seed into rows in the fixed insert order.
function catalogRows(cards, sets, symbols) {
  const oracleEntries = [...cards.oracles.entries()]
    .map(([id, oracle]) => ({ id, ...oracle }))
    .sort((left, right) => compareCodePoints(left.fields.name, right.fields.name) || compareCodePoints(left.id, right.id));
  const keys = new Map(oracleEntries.map((entry, index) => [entry.id, index + 1]));
  const formats = legalityFormats(oracleEntries);
  const oracleRows = [];
  const faceRows = [];
  const searchRows = [];
  for (const { id, fields, printCount } of oracleEntries) {
    const key = keys.get(id);
    const label = `The Oracle card ${id}`;
    oracleRows.push([
      key, id, fields.name, fields.layout, fields.manaCost, fields.manaValue, fields.typeLine, fields.oracleText,
      fields.power, fields.toughness, fields.loyalty, fields.defense, fields.colors, fields.colorIdentity,
      fields.keywords, legalityLetters(fields, formats, label), fields.reserved, printCount,
    ]);
    for (const face of fields.faces) faceRows.push([key, ...face]);
    searchRows.push([key, fields.name, fields.searchTypeLine, fields.searchOracleText]);
  }
  const printRows = cards.prints
    .map((row) => [row[0], keys.get(row[1]), ...row.slice(2)])
    .sort((left, right) => compareCodePoints(left[0], right[0]));
  const setRows = sets
    .map((set) => [
      text(set.code), text(set.name), text(set.set_type), text(set.released_at), text(set.parent_set_code),
      Number.isInteger(set.card_count) ? set.card_count : null, flag(set.digital), text(set.icon_svg_uri),
    ])
    .sort((left, right) => compareCodePoints(left[0] ?? "", right[0] ?? ""));
  const symbolRows = symbols
    .map((symbol) => [text(symbol.symbol), text(symbol.english), text(symbol.svg_uri), flag(symbol.represents_mana), number(symbol.mana_value)])
    .sort((left, right) => compareCodePoints(left[0] ?? "", right[0] ?? ""));
  return { sets: setRows, oracleRows, faceRows, printRows, symbols: symbolRows, searchRows, formats };
}

// A build's temporary files: catalog.sqlite.<pid>.tmp (and its journal) and
// catalog-manifest.json.<pid>.tmp.
const TEMPORARY_NAME = /^(?:catalog\.sqlite|catalog-manifest\.json)\.(\d+)\.tmp(?:-journal)?$/;

function processIsGone(pid) {
  try {
    process.kill(pid, 0);
    return false;
  } catch (error) {
    return error.code === "ESRCH";
  }
}

// Removes the temporary files of builds that were interrupted: those whose process is no
// longer running. A running build's files are left alone.
function removeAbandonedTemporaries(outDirectory) {
  if (!existsSync(outDirectory)) return;
  for (const name of readdirSync(outDirectory)) {
    const match = TEMPORARY_NAME.exec(name);
    if (!match) continue;
    const pid = Number(match[1]);
    if (pid !== process.pid && processIsGone(pid)) rmSync(path.join(outDirectory, name), { force: true });
  }
}

export async function buildCatalog({ seedDirectory, outDirectory, force, report }) {
  const started = performance.now();
  removeAbandonedTemporaries(outDirectory);
  const inputs = await readInputs(seedDirectory);
  const version = sqliteVersion();
  if (!force && (await isUpToDate(outDirectory, inputs, version))) {
    report(UP_TO_DATE);
    return;
  }

  const cards = await readCards(inputs.files.cards);
  const sets = readJsonArray(inputs.files.sets, SEED_FILES.sets);
  const symbols = readJsonArray(inputs.files.symbology, SEED_FILES.symbology);
  checkCounts(inputs.seedManifest, {
    oracle_count: cards.oracles.size,
    print_count: cards.prints.length,
    set_count: sets.length,
    symbol_count: symbols.length,
  });
  const rows = catalogRows(cards, sets, symbols);

  mkdirSync(outDirectory, { recursive: true });
  const catalog = path.join(outDirectory, CATALOG_FILE);
  const catalogTemporary = `${catalog}.${process.pid}.tmp`;
  const manifestFile = path.join(outDirectory, MANIFEST_FILE);
  const manifestTemporary = `${manifestFile}.${process.pid}.tmp`;
  rmSync(catalogTemporary, { force: true });
  rmSync(`${catalogTemporary}-journal`, { force: true });
  let counts;
  try {
    try {
      counts = writeCatalog(catalogTemporary, inputs, rows);
    } catch (error) {
      if (error instanceof SeedError) throw error;
      throw new SeedError(`The seed could not be written to the catalog: ${error.message}`);
    }
    checkCounts(inputs.seedManifest, counts);
    const manifest = {
      builder_version: BUILDER_VERSION,
      catalog_bytes: statSync(catalogTemporary).size,
      catalog_sha256: await fileSha256(catalogTemporary),
      counts: { oracle_cards: counts.oracle_count, prints: counts.print_count, sets: counts.set_count, symbols: counts.symbol_count },
      format: MANIFEST_FORMAT,
      schema_sha256: inputs.schemaSha256,
      schema_version: SCHEMA_VERSION,
      seed: seedSection(inputs),
      sqlite_version: version,
    };
    writeFileSync(manifestTemporary, manifestText(manifest));
    // A journal, WAL, or shared-memory file left beside an older catalog would be applied to
    // the new one by the next writer that opens it.
    for (const suffix of SQLITE_SIDECARS) rmSync(`${catalog}${suffix}`, { force: true });
    renameSync(catalogTemporary, catalog);
    renameSync(manifestTemporary, manifestFile);
    const seconds = ((performance.now() - started) / 1000).toFixed(1);
    report(
      `Built ${catalog}: ${counts.print_count} prints, ${counts.oracle_count} Oracle cards, ${counts.set_count} sets, ` +
        `${counts.symbol_count} symbols, ${manifest.catalog_bytes} bytes, in ${seconds} s.`,
    );
  } finally {
    rmSync(catalogTemporary, { force: true });
    rmSync(`${catalogTemporary}-journal`, { force: true });
    rmSync(manifestTemporary, { force: true });
  }
}

// ── Command line ────────────────────────────────────────────────────────────────────

export function parseArguments(argv, cwd = process.cwd()) {
  const options = { seedDirectory: DEFAULT_SEED, outDirectory: DEFAULT_OUT, force: false };
  for (let index = 0; index < argv.length; index += 1) {
    const argument = argv[index];
    if (argument === "--force") {
      options.force = true;
    } else if (argument === "--seed" || argument === "--out") {
      const value = argv[index + 1];
      if (value === undefined || value === "" || value.startsWith("--")) throw new UsageError(`${argument} needs a folder.`);
      options[argument === "--seed" ? "seedDirectory" : "outDirectory"] = path.resolve(cwd, value);
      index += 1;
    } else {
      throw new UsageError(`Unknown argument: ${argument}`);
    }
  }
  return options;
}

export async function main(argv, { out = (line) => console.log(line), error = (line) => console.error(line) } = {}) {
  let options;
  try {
    options = parseArguments(argv);
  } catch (problem) {
    if (!(problem instanceof UsageError)) throw problem;
    error(problem.message);
    error(USAGE);
    return 2;
  }
  try {
    await buildCatalog({ ...options, report: out });
    return 0;
  } catch (problem) {
    // A seed or count error, or a file the script cannot read or write: one line, exit 1.
    error(problem instanceof SeedError ? problem.message : `Could not build the catalog: ${problem?.message ?? problem}`);
    return 1;
  }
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
  process.exitCode = await main(process.argv.slice(2));
}
