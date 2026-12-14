import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { chmodSync, cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, statSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { DatabaseSync } from "node:sqlite";
import { after, describe, test } from "node:test";
import { fileURLToPath } from "node:url";
import { gunzipSync, gzipSync } from "node:zlib";

import { ArrayElementSplitter } from "./build-catalog.mjs";

const SCRIPT = fileURLToPath(new URL("./build-catalog.mjs", import.meta.url));
const FIXTURE = fileURLToPath(new URL("./fixtures/catalog-seed", import.meta.url));
const SCHEMA = fileURLToPath(
  new URL("../../src/ios/Packages/GrimoireData/Sources/GrimoireData/Resources/catalog-schema.sql", import.meta.url),
);
const CARDS = "default_cards_seed.json.gz";
const SEED_MANIFEST = "default_cards_seed_manifest.json";

// The fixture's print and Oracle ids (scripts/ios/fixtures/catalog-seed).
const PRINT = (n) => `00000000-0000-4000-8000-00000000000${n}`;
const ORACLE = (n) => `10000000-0000-4000-8000-00000000000${n}`;
// A normal print and a reversible_card print of one Oracle card; the reversible one has the smaller id.
const TIDE_NORMAL = "00000000-0000-4000-8000-0000000000b1";
const TIDE_REVERSIBLE = "00000000-0000-4000-8000-0000000000a1";

const scratch = mkdtempSync(path.join(tmpdir(), "grimoire-catalog-test-"));
after(() => rmSync(scratch, { recursive: true, force: true }));
let folders = 0;
function folder(name) {
  folders += 1;
  return path.join(scratch, `${folders}-${name}`);
}

function runBuild(...args) {
  const result = spawnSync(process.execPath, [SCRIPT, ...args], { encoding: "utf8" });
  return { status: result.status, stdout: result.stdout, stderr: result.stderr };
}

// Builds the fixture (or `seed`) into a new folder and asserts it succeeded.
function build(seed = FIXTURE, name = "out") {
  const out = folder(name);
  const result = runBuild("--seed", seed, "--out", out);
  assert.equal(result.status, 0, result.stderr);
  return out;
}

function readCards(seed) {
  return JSON.parse(gunzipSync(readFileSync(path.join(seed, CARDS))).toString("utf8"));
}

// A copy of the fixture seed, with the cards array and the seed manifest optionally changed.
function seedCopy({ cards, manifest } = {}) {
  const seed = folder("seed");
  cpSync(FIXTURE, seed, { recursive: true });
  if (cards) {
    writeFileSync(path.join(seed, CARDS), gzipSync(Buffer.from(JSON.stringify(cards(readCards(seed))))));
  }
  if (manifest) {
    const file = path.join(seed, SEED_MANIFEST);
    writeFileSync(file, `${JSON.stringify(manifest(JSON.parse(readFileSync(file, "utf8"))), null, 2)}\n`);
  }
  return seed;
}

function sha256(file) {
  return createHash("sha256").update(readFileSync(file)).digest("hex");
}

// A failure reported as a message, not a stack trace.
function assertCleanFailure(result) {
  assert.equal(result.status, 1, result.stderr);
  assert.equal(result.stderr.trim().split("\n").length, 1, result.stderr);
  assert.doesNotMatch(result.stderr, /^\s+at /m, result.stderr);
}

function readManifest(out) {
  return JSON.parse(readFileSync(path.join(out, "catalog-manifest.json"), "utf8"));
}

function query(out, sql, ...params) {
  const database = new DatabaseSync(path.join(out, "catalog.sqlite"), { readOnly: true });
  try {
    return database.prepare(sql).all(...params).map((row) => ({ ...row }));
  } finally {
    database.close();
  }
}

function info(out) {
  return Object.fromEntries(query(out, "SELECT key, value FROM catalog_info").map((row) => [row.key, row.value]));
}

const built = build();

describe("determinism", () => {
  test("two builds into two folders give byte-identical files", () => {
    const again = build();
    for (const file of ["catalog.sqlite", "catalog-manifest.json"]) {
      assert.ok(readFileSync(path.join(built, file)).equals(readFileSync(path.join(again, file))), file);
    }
  });

  test("the same rows in shuffled order give the same catalog bytes", () => {
    // Each Oracle card with two prints gets them in the other order: P2 before P1, and the
    // reversible Tide Rider print before the normal one.
    const order = [5, 2, 9, 1, 7, 0, 4, 6, 8, 3];
    const shuffled = seedCopy({ cards: (cards) => order.map((index) => cards[index]) });
    const ids = readCards(shuffled).map((card) => card.id);
    assert.ok(ids.indexOf(PRINT(2)) < ids.indexOf(PRINT(1)));
    assert.ok(ids.indexOf(TIDE_REVERSIBLE) < ids.indexOf(TIDE_NORMAL));
    assert.ok(readCards(FIXTURE).map((card) => card.id).indexOf(TIDE_NORMAL) < readCards(FIXTURE).map((card) => card.id).indexOf(TIDE_REVERSIBLE));
    const out = build(shuffled);
    assert.ok(readFileSync(path.join(built, "catalog.sqlite")).equals(readFileSync(path.join(out, "catalog.sqlite"))));
    // Only the cards file's own hash differs between the two manifests.
    const left = readManifest(built);
    const right = readManifest(out);
    assert.notEqual(left.seed.cards_sha256, right.seed.cards_sha256);
    right.seed.cards_sha256 = left.seed.cards_sha256;
    assert.deepEqual(right, left);
  });
});

describe("manifest", () => {
  test("records the counts, hashes, versions, and the catalog's hash and size", () => {
    const manifest = readManifest(built);
    const catalog = path.join(built, "catalog.sqlite");
    const sqliteVersion = new DatabaseSync(":memory:").prepare("SELECT sqlite_version() AS version").get().version;
    assert.deepEqual(manifest, {
      builder_version: 1,
      catalog_bytes: statSync(catalog).size,
      catalog_sha256: sha256(catalog),
      counts: { oracle_cards: 6, prints: 8, sets: 3, symbols: 3 },
      format: "grimoire-ios-catalog",
      schema_sha256: sha256(SCHEMA),
      schema_version: 1,
      seed: {
        cards_sha256: sha256(path.join(FIXTURE, CARDS)),
        generated_at: "2026-01-02T03:04:05Z",
        manifest_sha256: sha256(path.join(FIXTURE, SEED_MANIFEST)),
        sets_sha256: sha256(path.join(FIXTURE, "sets_seed.json")),
        source_updated_at: "2026-01-01T10:00:00Z",
        symbology_sha256: sha256(path.join(FIXTURE, "symbology_seed.json")),
      },
      sqlite_version: sqliteVersion,
    });
  });

  test("is written with sorted keys, two-space indentation, and a final newline", () => {
    const text = readFileSync(path.join(built, "catalog-manifest.json"), "utf8");
    assert.ok(text.endsWith("}\n"));
    assert.match(text, /^\{\n {2}"builder_version": 1,\n/);
  });

  test("catalog_info holds the manifest's counts and the seed's facts", () => {
    const manifest = readManifest(built);
    assert.deepEqual(info(built), {
      builder_version: "1",
      legality_formats: "commander,modern,pauper,vintage",
      oracle_count: String(manifest.counts.oracle_cards),
      print_count: String(manifest.counts.prints),
      schema_version: "1",
      seed_generated_at: "2026-01-02T03:04:05Z",
      seed_manifest_sha256: manifest.seed.manifest_sha256,
      seed_source_updated_at: "2026-01-01T10:00:00Z",
      set_count: String(manifest.counts.sets),
      symbol_count: String(manifest.counts.symbols),
    });
    assert.deepEqual(query(built, "PRAGMA user_version"), [{ user_version: 1 }]);
  });
});

describe("rows", () => {
  test("the row without a collector number and the reversible card whose faces disagree are absent", () => {
    const ids = query(built, "SELECT id FROM prints ORDER BY id").map((row) => row.id);
    assert.deepEqual(ids, [PRINT(1), PRINT(2), PRINT(3), PRINT(4), PRINT(5), PRINT(8), TIDE_REVERSIBLE, TIDE_NORMAL]);
    const oracles = query(built, "SELECT id FROM oracle_cards ORDER BY id").map((row) => row.id);
    assert.deepEqual(oracles, [ORACLE(1), ORACLE(2), ORACLE(3), ORACLE(4), ORACLE(8), ORACLE(9)]);
  });

  test("the reversible card whose faces share an Oracle id is kept under it", () => {
    const [row] = query(
      built,
      "SELECT o.id, o.name, o.type_line, o.mana_value FROM prints p JOIN oracle_cards o ON o.key = p.oracle_key WHERE p.id = ?",
      PRINT(5),
    );
    assert.deepEqual(row, { id: ORACLE(4), name: "Mirror Sprite // Mirror Sprite", type_line: null, mana_value: null });
    assert.equal(query(built, "SELECT count(*) AS n FROM oracle_faces f JOIN oracle_cards o ON o.key = f.oracle_key WHERE o.id = ?", ORACLE(4))[0].n, 2);
  });

  test("Oracle keys follow name, then id, and Oracle fields come from the smallest print id", () => {
    const rows = query(built, "SELECT key, name, colors, color_identity, keywords, print_count FROM oracle_cards ORDER BY key");
    assert.deepEqual(rows, [
      { key: 1, name: "Ember Path // Ash Wolf", colors: "RG", color_identity: "RG", keywords: "[]", print_count: 1 },
      { key: 2, name: "Lightwick Lantern", colors: "WR", color_identity: "WR", keywords: '["Flash","Ward"]', print_count: 2 },
      { key: 3, name: "Lumière Vale", colors: "", color_identity: "W", keywords: "[]", print_count: 1 },
      { key: 4, name: "Mirror Sprite // Mirror Sprite", colors: "U", color_identity: "U", keywords: '["Flying"]', print_count: 1 },
      { key: 5, name: "Quiet Meadow", colors: "", color_identity: "", keywords: "[]", print_count: 1 },
      { key: 6, name: "Tide Rider", colors: "U", color_identity: "U", keywords: "[]", print_count: 2 },
    ]);
  });

  test("a reversible_card print never supplies Oracle fields while the card has another print", () => {
    const [row] = query(built, "SELECT name, layout, mana_cost, type_line, oracle_text FROM oracle_cards WHERE id = ?", ORACLE(9));
    assert.deepEqual(row, {
      name: "Tide Rider",
      layout: "normal",
      mana_cost: "{1}{U}",
      type_line: "Creature — Merfolk",
      oracle_text: "Tide Rider slips past walls.",
    });
    assert.equal(query(built, "SELECT count(*) AS n FROM oracle_faces WHERE oracle_key = 6")[0].n, 0);
  });

  test("a string with braces, quotes, and an escaped quote survives the split", () => {
    const [row] = query(built, "SELECT oracle_text FROM oracle_cards WHERE key = 2");
    assert.equal(row.oracle_text, '{T}: Add {R}. Name it "Wick}" or \\"Lamp{\\".');
  });

  test("faces keep their order and fields", () => {
    const faces = query(built, "SELECT face_index, name, mana_cost, type_line, power, toughness FROM oracle_faces WHERE oracle_key = 1 ORDER BY face_index");
    assert.deepEqual(faces, [
      { face_index: 0, name: "Ember Path", mana_cost: "{1}{R}", type_line: "Instant", power: null, toughness: null },
      { face_index: 1, name: "Ash Wolf", mana_cost: "{1}{G}", type_line: "Creature — Wolf", power: "2", toughness: "2" },
    ]);
  });

  test("prices are stored as the seed's text and absent prices as NULL", () => {
    const columns = "price_usd, price_usd_foil, price_usd_etched, price_eur, price_eur_foil, price_tix";
    assert.deepEqual(query(built, `SELECT ${columns} FROM prints WHERE id = ?`, PRINT(1)), [
      { price_usd: "0.25", price_usd_foil: "1.50", price_usd_etched: "3.00", price_eur: "0.20", price_eur_foil: "1.10", price_tix: "0.02" },
    ]);
    assert.deepEqual(query(built, `SELECT ${columns} FROM prints WHERE id = ?`, PRINT(3)), [
      { price_usd: null, price_usd_foil: null, price_usd_etched: null, price_eur: null, price_eur_foil: null, price_tix: null },
    ]);
    // An empty price string is absent.
    assert.deepEqual(query(built, "SELECT price_usd, price_eur FROM prints WHERE id = ?", PRINT(2)), [{ price_usd: "0.40", price_eur: null }]);
  });

  test("finish flags follow the seed's finishes", () => {
    const rows = query(built, "SELECT id, has_nonfoil, has_foil, has_etched FROM prints WHERE id IN (?, ?, ?) ORDER BY id", PRINT(1), PRINT(3), PRINT(5));
    assert.deepEqual(rows, [
      { id: PRINT(1), has_nonfoil: 1, has_foil: 1, has_etched: 1 },
      { id: PRINT(3), has_nonfoil: 1, has_foil: 0, has_etched: 0 },
      { id: PRINT(5), has_nonfoil: 0, has_foil: 1, has_etched: 0 },
    ]);
  });

  test("legalities hold one letter per format in legality_formats order", () => {
    assert.equal(info(built).legality_formats, "commander,modern,pauper,vintage");
    const rows = query(built, "SELECT key, legalities FROM oracle_cards ORDER BY key");
    assert.deepEqual(rows.map((row) => row.legalities), ["LLNL", "LBNR", "LLLL", "LNNL", "RNBL", "LLLL"]);
    // Ember Path (the first Oracle card by name) and Quiet Meadow list their legalities in the
    // seed in reverse format order, so neither the seed's key order nor the first card's sets
    // the format list.
    for (const id of [PRINT(4), PRINT(3)]) {
      const card = readCards(FIXTURE).find((row) => row.id === id);
      assert.deepEqual(Object.keys(card.legalities), ["vintage", "pauper", "modern", "commander"], id);
    }
  });

  test("image_back is set only for the card whose faces carry images", () => {
    const rows = query(built, "SELECT id, image_front, image_back FROM prints ORDER BY id");
    const back = rows.filter((row) => row.image_back !== null);
    assert.deepEqual(back, [
      {
        id: PRINT(4),
        image_front: `https://images.example.test/normal/front/${PRINT(4)}.jpg`,
        image_back: `https://images.example.test/normal/back/${PRINT(4)}.jpg`,
      },
    ]);
    assert.ok(rows.every((row) => row.image_front?.includes("/normal/")));
  });

  test("sets and symbols are copied", () => {
    assert.deepEqual(query(built, "SELECT code, parent_set_code, card_count, digital FROM sets ORDER BY code"), [
      { code: "aaa", parent_set_code: null, card_count: 4, digital: 0 },
      { code: "bbb", parent_set_code: null, card_count: 3, digital: 0 },
      { code: "pbb", parent_set_code: "bbb", card_count: 3, digital: 1 },
    ]);
    assert.deepEqual(query(built, "SELECT symbol, svg_uri IS NULL AS no_svg, represents_mana, mana_value FROM symbols ORDER BY symbol"), [
      { symbol: "{2}", no_svg: 1, represents_mana: 1, mana_value: 2 },
      { symbol: "{T}", no_svg: 0, represents_mana: 0, mana_value: 0 },
      { symbol: "{W}", no_svg: 0, represents_mana: 1, mana_value: 1 },
    ]);
  });
});

describe("search", () => {
  const match = (text) => query(built, "SELECT rowid FROM oracle_search WHERE oracle_search MATCH ? ORDER BY rowid", text).map((row) => row.rowid);

  test("a prefix query finds the name", () => {
    assert.deepEqual(match("lig*"), [2]);
  });

  test("a query without the diacritic finds the diacritic name", () => {
    assert.deepEqual(match("lumiere"), [3]);
  });

  test("face text is searchable when the card has no top-level value", () => {
    assert.deepEqual(match("damage"), [1]);
    assert.deepEqual(match("faerie"), [4]);
  });
});

describe("up to date", () => {
  test("a second run without --force writes nothing", () => {
    const out = build();
    const catalog = path.join(out, "catalog.sqlite");
    const before = statSync(catalog).mtimeMs;
    const manifest = readFileSync(path.join(out, "catalog-manifest.json"));
    const result = runBuild("--seed", FIXTURE, "--out", out);
    assert.equal(result.status, 0, result.stderr);
    assert.equal(result.stdout.trim(), "Catalog is up to date.");
    assert.equal(statSync(catalog).mtimeMs, before);
    assert.ok(readFileSync(path.join(out, "catalog-manifest.json")).equals(manifest));
  });

  test("--force rebuilds the same bytes", () => {
    const out = build();
    const before = readFileSync(path.join(out, "catalog.sqlite"));
    const result = runBuild("--seed", FIXTURE, "--out", out, "--force");
    assert.equal(result.status, 0, result.stderr);
    assert.notEqual(result.stdout.trim(), "Catalog is up to date.");
    assert.ok(readFileSync(path.join(out, "catalog.sqlite")).equals(before));
  });

  test("a catalog edited after its build is rebuilt without --force", () => {
    const out = build();
    const catalog = path.join(out, "catalog.sqlite");
    const original = readFileSync(catalog);
    const edited = Buffer.from(original);
    edited[edited.length - 1] ^= 0xff;
    writeFileSync(catalog, edited);
    const result = runBuild("--seed", FIXTURE, "--out", out);
    assert.equal(result.status, 0, result.stderr);
    assert.notEqual(result.stdout.trim(), "Catalog is up to date.");
    assert.ok(readFileSync(catalog).equals(original));
  });
});

describe("rebuilds", () => {
  test("a manifest with another sqlite_version is rebuilt without --force", () => {
    const out = build();
    const file = path.join(out, "catalog-manifest.json");
    const original = readFileSync(file);
    writeFileSync(file, original.toString("utf8").replace(/"sqlite_version": "[^"]*"/, '"sqlite_version": "0.0.0"'));
    const result = runBuild("--seed", FIXTURE, "--out", out);
    assert.equal(result.status, 0, result.stderr);
    assert.notEqual(result.stdout.trim(), "Catalog is up to date.");
    assert.ok(readFileSync(file).equals(original));
  });

  test("a manifest that is not a JSON object is rebuilt without --force", () => {
    const out = build();
    const file = path.join(out, "catalog-manifest.json");
    const original = readFileSync(file);
    writeFileSync(file, "null\n");
    const result = runBuild("--seed", FIXTURE, "--out", out);
    assert.equal(result.status, 0, result.stderr);
    assert.ok(readFileSync(file).equals(original));
  });

  test("a running build's temporary files in the folder are left alone", () => {
    const out = folder("out");
    mkdirSync(out, { recursive: true });
    // This test process is running, so its pid stands for another build in progress.
    const others = [`catalog.sqlite.${process.pid}.tmp`, `catalog.sqlite.${process.pid}.tmp-journal`, `catalog-manifest.json.${process.pid}.tmp`];
    for (const name of others) writeFileSync(path.join(out, name), "another run");
    const result = runBuild("--seed", FIXTURE, "--out", out);
    assert.equal(result.status, 0, result.stderr);
    for (const name of others) assert.equal(readFileSync(path.join(out, name), "utf8"), "another run", name);
  });

  test("an interrupted build's temporary files are removed when its process is gone", () => {
    const out = build();
    // A pid above every system's limit names no process.
    const dead = 2147483646;
    assert.throws(() => process.kill(dead, 0), { code: "ESRCH" });
    const leftovers = [`catalog.sqlite.${dead}.tmp`, `catalog.sqlite.${dead}.tmp-journal`, `catalog-manifest.json.${dead}.tmp`];
    for (const name of leftovers) writeFileSync(path.join(out, name), "interrupted");
    const unrelated = path.join(out, "notes.tmp");
    writeFileSync(unrelated, "kept");
    const result = runBuild("--seed", FIXTURE, "--out", out);
    assert.equal(result.status, 0, result.stderr);
    assert.equal(result.stdout.trim(), "Catalog is up to date.");
    for (const name of leftovers) assert.equal(existsSync(path.join(out, name)), false, name);
    assert.equal(readFileSync(unrelated, "utf8"), "kept");
  });

  test("stale journal, WAL, and shared-memory files beside the catalog are removed", () => {
    const out = build();
    for (const suffix of ["-journal", "-wal", "-shm"]) writeFileSync(path.join(out, `catalog.sqlite${suffix}`), "stale");
    const result = runBuild("--seed", FIXTURE, "--out", out, "--force");
    assert.equal(result.status, 0, result.stderr);
    for (const suffix of ["-journal", "-wal", "-shm"]) assert.equal(existsSync(path.join(out, `catalog.sqlite${suffix}`)), false, suffix);
  });
});

describe("errors", () => {
  test("a seed manifest whose print_count is off by one exits 1 and leaves the existing files", () => {
    const out = build();
    const catalog = readFileSync(path.join(out, "catalog.sqlite"));
    const manifest = readFileSync(path.join(out, "catalog-manifest.json"));
    const seed = seedCopy({ manifest: (value) => ({ ...value, print_count: value.print_count + 1 }) });
    const result = runBuild("--seed", seed, "--out", out);
    assert.equal(result.status, 1);
    assert.match(result.stderr, /print_count/);
    assert.match(result.stderr, /\b8\b/);
    assert.match(result.stderr, /\b9\b/);
    assert.ok(readFileSync(path.join(out, "catalog.sqlite")).equals(catalog));
    assert.ok(readFileSync(path.join(out, "catalog-manifest.json")).equals(manifest));
  });

  test("an unknown legality status exits 1", () => {
    const seed = seedCopy({
      cards: (cards) => cards.map((card, index) => (index === 0 ? { ...card, legalities: { ...card.legalities, modern: "suspended" } } : card)),
    });
    const out = folder("out");
    const result = runBuild("--seed", seed, "--out", out);
    assert.equal(result.status, 1);
    assert.match(result.stderr, /suspended/);
  });

  test("a price that is a number exits 1", () => {
    const seed = seedCopy({
      cards: (cards) => cards.map((card, index) => (index === 0 ? { ...card, prices: { ...card.prices, usd: 0.25 } } : card)),
    });
    const result = runBuild("--seed", seed, "--out", folder("out"));
    assertCleanFailure(result);
    assert.match(result.stderr, /usd/);
  });

  test("an unknown colour on a print that does not supply the Oracle fields exits 1", () => {
    const seed = seedCopy({
      cards: (cards) => cards.map((card) => (card.id === PRINT(2) ? { ...card, colors: ["X"] } : card)),
    });
    const result = runBuild("--seed", seed, "--out", folder("out"));
    assertCleanFailure(result);
    assert.match(result.stderr, /"X"/);
  });

  test("a seed manifest that is not a JSON object exits 1 with a message", () => {
    const seed = seedCopy();
    writeFileSync(path.join(seed, SEED_MANIFEST), "null\n");
    assertCleanFailure(runBuild("--seed", seed, "--out", folder("out")));
  });

  test("--out naming a file exits 1 with a message", () => {
    const file = folder("file");
    writeFileSync(file, "not a folder");
    assertCleanFailure(runBuild("--seed", FIXTURE, "--out", file));
  });

  test("a seed file that cannot be read exits 1 with a message", { skip: process.getuid?.() === 0 }, () => {
    const seed = seedCopy();
    chmodSync(path.join(seed, "sets_seed.json"), 0o000);
    try {
      assertCleanFailure(runBuild("--seed", seed, "--out", folder("out")));
    } finally {
      chmodSync(path.join(seed, "sets_seed.json"), 0o644);
    }
  });

  test("a failed rename exits 1 with a message", () => {
    const out = folder("out");
    mkdirSync(path.join(out, "catalog.sqlite", "blocker"), { recursive: true });
    assertCleanFailure(runBuild("--seed", FIXTURE, "--out", out, "--force"));
  });

  test("unknown arguments exit 2", () => {
    for (const args of [["--seeds", FIXTURE], ["--out"], ["extra"]]) {
      const result = runBuild(...args);
      assert.equal(result.status, 2, args.join(" "));
      assert.match(result.stderr, /Usage: node scripts\/ios\/build-catalog\.mjs/);
    }
  });
});

describe("array element splitter", () => {
  const ARRAY = '[ {"a":"x{y}\\"z\\\\","b":[1,{"c":"]"}]} ,{"name":"Lumière ✨ ü"},\n{}]';
  const EXPECTED = JSON.parse(ARRAY);

  function split(chunks) {
    const splitter = new ArrayElementSplitter();
    const elements = [];
    for (const chunk of chunks) elements.push(...splitter.push(chunk));
    splitter.finish();
    return elements.map((element) => JSON.parse(element.toString("utf8")));
  }

  test("splits a whole buffer", () => {
    assert.deepEqual(split([Buffer.from(ARRAY)]), EXPECTED);
  });

  test("handles a chunk boundary at every byte, including inside strings, escapes, and multibyte characters", () => {
    const bytes = Buffer.from(ARRAY);
    for (let cut = 1; cut < bytes.length; cut += 1) {
      assert.deepEqual(split([bytes.subarray(0, cut), bytes.subarray(cut)]), EXPECTED, `cut at ${cut}`);
    }
    assert.deepEqual(split([...bytes].map((byte) => Buffer.from([byte]))), EXPECTED);
  });

  test("a boundary between the two bytes of a backslash escape keeps the quote inside the string", () => {
    const text = '[{"a":"\\"}"},{"b":1}]';
    const bytes = Buffer.from(text);
    const cut = text.indexOf("\\") + 1;
    assert.deepEqual(split([bytes.subarray(0, cut), bytes.subarray(cut)]), [{ a: '"}' }, { b: 1 }]);
  });

  test("a multibyte character split across chunks is rejoined", () => {
    const bytes = Buffer.from('[{"n":"✨"}]');
    const start = bytes.indexOf(0xe2);
    assert.deepEqual(split([bytes.subarray(0, start + 1), bytes.subarray(start + 1, start + 2), bytes.subarray(start + 2)]), [{ n: "✨" }]);
  });

  test("an unclosed array, a non-object element, or text after the array is an error", () => {
    assert.throws(() => split([Buffer.from('[{"a":1}')]), /ends before/);
    assert.throws(() => split([Buffer.from("[1]")]), /not a JSON object/);
    assert.throws(() => split([Buffer.from("[]x")]), /after the array/);
    assert.throws(() => split([Buffer.from("{}")]), /not a JSON array/);
  });

  test("a missing or an extra comma is an error", () => {
    for (const text of ["[{}{}]", "[,{}]", "[{},]", "[{},,{}]", "[{} {}]"]) {
      assert.throws(() => split([Buffer.from(text)]), /comma/, text);
    }
    assert.deepEqual(split([Buffer.from("[]")]), []);
    assert.deepEqual(split([Buffer.from(" [ {} , {} ] ")]), [{}, {}]);
  });
});

// Any change to the builder's output bumps BUILDER_VERSION (design, Decision 5): the
// up-to-date check compares it, so without a bump an old catalog would pass as current. The
// script's source is pinned with its version, so any edit fails here until its author
// decides: if the catalog or manifest bytes can change, bump BUILDER_VERSION; either way,
// pin the new version and hash.
const PINNED_BUILDER = { version: 1, sha256: "81fbcfc83612c5adb03d1bb739d7cfb3411bcd7055a2ff1e922600efb433e117" };

describe("builder version pin", () => {
  test("the builder's source is the one pinned with its BUILDER_VERSION", () => {
    const source = readFileSync(SCRIPT, "utf8").replaceAll("\r\n", "\n");
    const sha256 = createHash("sha256").update(source).digest("hex");
    const version = Number(/^export const BUILDER_VERSION = (\d+);$/m.exec(source)?.[1]);
    assert.equal(version, PINNED_BUILDER.version, `BUILDER_VERSION is ${version}; pin it and the script's hash (${sha256}) here.`);
    assert.equal(
      sha256,
      PINNED_BUILDER.sha256,
      `build-catalog.mjs changed (sha256 ${sha256}) while BUILDER_VERSION stayed ${version}. If the change can alter the catalog or manifest, bump BUILDER_VERSION; then pin the version and hash here.`,
    );
  });
});
