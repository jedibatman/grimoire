// Tests for the coverage tracking tool. The committed-data tests read the committed seed; every
// other test builds a small synthetic catalog in a temporary directory. The synthetic cards, decks,
// and capabilities are invented, so no fixture holds Oracle text.
import { test } from "node:test";
import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { gzipSync } from "node:zlib";
import { createHash } from "node:crypto";

const TOOL = fileURLToPath(new URL("./staple-coverage.mjs", import.meta.url));
const DATA = fileURLToPath(new URL("./data/", import.meta.url));

function runTool(args) {
  const result = spawnSync(process.execPath, [TOOL, ...args], { encoding: "utf8" });
  return { status: result.status, stdout: result.stdout, stderr: result.stderr };
}

function scratch(t) {
  const dir = mkdtempSync(join(tmpdir(), "rules-coverage-"));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  return dir;
}

const sha256 = (path) => createHash("sha256").update(readFileSync(path)).digest("hex");
const readJson = (path) => JSON.parse(readFileSync(path, "utf8"));
const writeJson = (path, value) => writeFileSync(path, `${JSON.stringify(value, null, 2)}\n`);

function copyCommittedData(t) {
  const dir = join(scratch(t), "data");
  cpSync(DATA, dir, { recursive: true });
  return dir;
}

// ---------- committed data ----------

test("the committed outputs regenerate byte-identically", () => {
  const before = sha256(join(DATA, "staple-coverage.json")) + sha256(join(DATA, "deck-milestones.json"));
  const result = runTool(["check"]);
  assert.equal(result.status, 0, result.stderr);
  assert.match(result.stdout, /regenerate byte-identically/);
  assert.equal(sha256(join(DATA, "staple-coverage.json")) + sha256(join(DATA, "deck-milestones.json")), before);
});

test("a seed or seed manifest that differs from its pin is a seed mismatch", (t) => {
  for (const field of ["sha256", "manifestSha256"]) {
    const data = copyCommittedData(t);
    const inputs = readJson(join(data, "inputs.json"));
    inputs.seed[field] = "0".repeat(64);
    writeJson(join(data, "inputs.json"), inputs);
    const result = runTool(["check", "--data", data]);
    assert.equal(result.status, 3, field);
    assert.match(result.stderr, /^seed-mismatch: seed (manifest )?digest /, field);
    for (const mode of ["rank", "deck"]) {
      const out = join(data, `${mode}-out.json`);
      const written = runTool([mode, "--data", data, "--out", out]);
      assert.equal(written.status, 3, `${mode} ${field}`);
      assert.equal(existsSync(out), false, `${mode} ${field}`);
    }
  }
});

test("a seed mismatch is reported before any other pin", (t) => {
  const data = copyCommittedData(t);
  writeFileSync(join(data, "deck-capability-map.json"), `${readFileSync(join(data, "deck-capability-map.json"), "utf8")} `);
  const inputs = readJson(join(data, "inputs.json"));
  inputs.seed.sha256 = "0".repeat(64);
  writeJson(join(data, "inputs.json"), inputs);
  const result = runTool(["check", "--data", data]);
  assert.equal(result.status, 3);
  assert.match(result.stderr, /^seed-mismatch:/);
});

test("another input that differs from its pin is refused, not a seed mismatch", (t) => {
  const data = copyCommittedData(t);
  writeFileSync(join(data, "capability-taxonomy.json"), `${readFileSync(join(data, "capability-taxonomy.json"), "utf8")} `);
  const result = runTool(["check", "--data", data]);
  assert.equal(result.status, 1);
  assert.match(result.stderr, /^refusing: capability taxonomy digest /);
  assert.doesNotMatch(result.stderr, /seed-mismatch/);
  for (const mode of ["rank", "deck"]) {
    const out = join(data, `${mode}-out.json`);
    const refused = runTool([mode, "--data", data, "--out", out]);
    assert.equal(refused.status, 1, mode);
    assert.match(refused.stderr, /^refusing: capability taxonomy digest /, mode);
    assert.equal(existsSync(out), false, mode);
  }
});

test("a stale output fails the check and is named", (t) => {
  const data = copyCommittedData(t);
  const path = join(data, "staple-coverage.json");
  writeFileSync(path, `${readFileSync(path, "utf8")} `);
  const result = runTool(["check", "--data", data]);
  assert.equal(result.status, 1);
  assert.match(result.stderr, /stale: .*staple-coverage\.json differs/);
  assert.doesNotMatch(result.stderr, /deck-milestones\.json differs/);
});

test("pin leaves unchanged files byte-identical and re-pins only what changed", (t) => {
  const data = copyCommittedData(t);
  const inputsPath = join(data, "inputs.json");
  const original = readFileSync(inputsPath, "utf8");
  let result = runTool(["pin", "--data", data]);
  assert.equal(result.status, 0, result.stderr);
  assert.match(result.stdout, /unchanged/);
  assert.equal(readFileSync(inputsPath, "utf8"), original);

  writeFileSync(join(data, "capability-taxonomy.json"), `${readFileSync(join(data, "capability-taxonomy.json"), "utf8")} `);
  result = runTool(["pin", "--data", data]);
  assert.equal(result.status, 0, result.stderr);
  const before = JSON.parse(original);
  const after = readJson(inputsPath);
  assert.notEqual(after.digests.capabilityTaxonomy, before.digests.capabilityTaxonomy);
  assert.deepEqual({ ...after, digests: { ...after.digests, capabilityTaxonomy: null } }, { ...before, digests: { ...before.digests, capabilityTaxonomy: null } });

  // The re-pinned input is accepted; the outputs, which record its digest, are now stale.
  result = runTool(["check", "--data", data]);
  assert.equal(result.status, 1);
  assert.match(result.stderr, /stale: .*staple-coverage\.json differs/);
  assert.match(result.stderr, /stale: .*deck-milestones\.json differs/);
  assert.doesNotMatch(result.stderr, /refusing: capability taxonomy/);
});

// ---------- a synthetic catalog ----------

const id = (n) => `00000000-0000-4000-8000-${String(n).padStart(12, "0")}`;
const CARD = {
  widget: { oracle_id: id(1), name: "Alpha Widget", type_line: "Artifact", edhrec_rank: 1 },
  gadget: { oracle_id: id(2), name: "Beta Gadget", type_line: "Instant", edhrec_rank: 2 },
  trinket: { oracle_id: id(3), name: "Gamma Trinket", type_line: "Sorcery", edhrec_rank: 3 },
  bauble: { oracle_id: id(4), name: "Delta Bauble", type_line: "Enchantment", edhrec_rank: 4 },
  field: { oracle_id: id(5), name: "Echo Field", type_line: "Land", edhrec_rank: 5 },
  relic: { oracle_id: id(6), name: "Hidden Relic", type_line: "Artifact" },
  flat: { oracle_id: id(7), name: "Pale Flat", type_line: "Basic Land" },
  warden: { oracle_id: id(8), name: "Zephyr Warden", type_line: "Legendary Creature", color_identity: ["W"] },
  regent: { oracle_id: id(9), name: "Ember Regent", type_line: "Legendary Creature", color_identity: ["R"] },
};

const seedCard = (card) => ({ layout: "normal", color_identity: [], legalities: { commander: "legal" }, ...card });

function writeSeed(dir, cards) {
  const seed = join(dir, "seed.json.gz");
  writeFileSync(seed, gzipSync(JSON.stringify(cards.map(seedCard))));
  const manifest = join(dir, "manifest.json");
  writeJson(manifest, { generated_at: "2026-01-01T00:00:00Z", source_updated_at: "2026-01-01T00:00:00Z", oracle_count: cards.length, print_count: cards.length });
  return { seed, manifest };
}

const deckEntry = (card, count) => ({ name: card.name, count, identifiers: { scryfallOracleId: card.oracle_id } });

const TAXONOMY = {
  schema: "capability-taxonomy-v1",
  capabilities: [
    { id: "cap.alpha", kind: "mechanic", effort: 2, present: false, prerequisites: ["cap.frame"] },
    { id: "cap.base", kind: "mechanic", effort: 1, present: true, prerequisites: [] },
    { id: "cap.beta", kind: "mechanic", effort: 1, present: false, prerequisites: [] },
    { id: "cap.frame", kind: "framework", effort: 5, present: false, prerequisites: [] },
    { id: "cap.gamma", kind: "mechanic", effort: 3, present: false, prerequisites: [] },
  ],
};

// Builds a complete data directory for the synthetic catalog through the tool's own modes:
// extract, deck-extract, the hand-written maps, pin, rank, and deck.
function buildWorld(t) {
  const dir = scratch(t);
  const data = join(dir, "data");
  mkdirSync(data);
  const { seed, manifest } = writeSeed(dir, Object.values(CARD));
  const report = join(dir, "report.json");
  writeJson(report, {
    report_type: "commander_catalog_coverage",
    versions: { capabilities: "test-capabilities-v1" },
    unsupported_cards: [CARD.gadget, CARD.trinket, CARD.bauble, CARD.relic].map((c) => ({
      oracle_card_id: c.oracle_id,
      requirements: c === CARD.gadget ? [{ code: "zeta_code" }, { code: "test_code" }] : [{ code: "test_code" }],
    })),
  });
  const deckList = join(dir, "DeckList.json");
  writeJson(deckList, { data: [{ fileName: "WardenDeck", name: "Warden Deck", code: "TST" }, { fileName: "RegentDeck", name: "Regent Deck", code: "TST" }] });
  const deck1 = join(dir, "WardenDeck.json");
  writeJson(deck1, { data: { name: "Warden Deck", code: "TST", commander: [deckEntry(CARD.warden, 1)], mainBoard: [deckEntry(CARD.flat, 95), deckEntry(CARD.widget, 1), deckEntry(CARD.gadget, 1), deckEntry(CARD.trinket, 1), deckEntry(CARD.relic, 1)] } });
  const deck2 = join(dir, "RegentDeck.json");
  writeJson(deck2, { data: { name: "Regent Deck", code: "TST", commander: [deckEntry(CARD.regent, 1)], mainBoard: [deckEntry(CARD.flat, 98), deckEntry(CARD.bauble, 1)] } });

  const inputs = join(data, "inputs.json");
  writeJson(inputs, {
    acceptedVariant: "V1",
    coverageReport: { sha256: sha256(report), capabilityVersion: "test-capabilities-v1" },
    digests: {},
    precons: { deckList: { sha256: sha256(deckList) }, decks: [{ fileName: "WardenDeck", sha256: sha256(deck1) }, { fileName: "RegentDeck", sha256: sha256(deck2) }] },
    seed: { sha256: sha256(seed), manifestSha256: sha256(manifest) },
  });
  const paths = ["--seed", seed, "--manifest", manifest];
  const ok = (args) => {
    const result = runTool(args);
    assert.equal(result.status, 0, `${args[0]}: ${result.stderr}`);
    return result;
  };
  ok(["extract", ...paths, "--variant", "V1", "--coverage", report, "--out", join(data, "staple-support.json")]);
  ok(["deck-extract", ...paths, "--inputs", inputs, "--coverage", report, "--decklist", deckList, "--decks", `${deck1},${deck2}`, "--out-decks", join(data, "milestone-decks.json"), "--out-support", join(data, "deck-support.json")]);
  writeJson(join(data, "capability-taxonomy.json"), TAXONOMY);
  const staple = (card, requires) => ({ oracleId: card.oracle_id, name: card.name, supported: requires.length === 0, requires });
  writeJson(join(data, "staple-capability-map.json"), {
    schema: "staple-capability-map-v1",
    staples: [staple(CARD.widget, []), staple(CARD.gadget, ["cap.beta"]), staple(CARD.trinket, ["cap.alpha"]), staple(CARD.bauble, ["cap.alpha"]), staple(CARD.field, [])],
  });
  writeJson(join(data, "deck-capability-map.json"), { schema: "deck-capability-map-v1", cards: [{ oracleId: CARD.relic.oracle_id, name: CARD.relic.name, supported: false, requires: ["cap.gamma"] }] });
  const withData = (args) => [...args, "--data", data, ...paths];
  ok(withData(["pin", "--coverage", report]));
  ok(withData(["rank"]));
  ok(withData(["deck"]));
  return { dir, data, seed, manifest, report, deckList, deck1, deck2, paths, withData, ok };
}

test("extract writes the staple support extract from the seed and the report", (t) => {
  const world = buildWorld(t);
  const support = readJson(join(world.data, "staple-support.json"));
  assert.equal(support.coverageSha256, sha256(world.report));
  assert.equal(support.capabilityVersion, "test-capabilities-v1");
  assert.equal(support.variant, "V1");
  assert.deepEqual(
    support.staples.map((s) => [s.name, s.group, s.position, s.supported, s.requirementCodes]),
    [
      ["Alpha Widget", "nonland", 1, true, []],
      ["Beta Gadget", "nonland", 2, false, ["test_code", "zeta_code"]],
      ["Gamma Trinket", "nonland", 3, false, ["test_code"]],
      ["Delta Bauble", "nonland", 4, false, ["test_code"]],
      ["Echo Field", "land", 1, true, []],
    ],
  );
  const wrong = join(world.dir, "wrong-report.json");
  writeJson(wrong, { report_type: "selected_table_coverage" });
  const result = runTool(["extract", ...world.paths, "--variant", "V1", "--coverage", wrong, "--out", join(world.dir, "out.json")]);
  assert.equal(result.status, 1);
  assert.match(result.stderr, /not a commander catalog coverage report/);
});

test("rank and deck compute the expected steps, points, and orders", (t) => {
  const world = buildWorld(t);
  const ranking = readJson(join(world.data, "staple-coverage.json"));
  assert.deepEqual(
    ranking.runs.unweighted.steps.map((s) => [s.members, s.cost, s.cumulativeCost, s.staplesUnlocked, s.cumulativeStaples]),
    [
      [["cap.beta"], 1, 1, ["Beta Gadget"], 3],
      [["cap.alpha", "cap.frame"], 7, 8, ["Delta Bauble", "Gamma Trinket"], 5],
    ],
  );
  assert.equal(ranking.today.supported, 2);
  const milestones = readJson(join(world.data, "deck-milestones.json"));
  assert.deepEqual(
    milestones.decks.map((d) => [d.deckId, d.absentClosure, d.pointsToPlayable, d.supportedToday, d.cardsToAuthor]),
    [
      [1, ["cap.alpha", "cap.beta", "cap.frame", "cap.gamma"], 11, 3, 3],
      [2, ["cap.alpha", "cap.frame"], 7, 2, 1],
    ],
  );
  assert.deepEqual(
    milestones.deckFirstOrder.map((d) => [d.deckId, d.cost, d.cumulativePoints]),
    [
      [2, 7, 7],
      [1, 4, 11],
    ],
  );
  assert.equal(runTool(world.withData(["check"])).status, 0);
});

test("rank refuses a prerequisite cycle and unsorted requirements", (t) => {
  const world = buildWorld(t);
  const taxonomyPath = join(world.data, "capability-taxonomy.json");
  const cyclic = structuredClone(TAXONOMY);
  cyclic.capabilities.find((c) => c.id === "cap.frame").prerequisites = ["cap.alpha"];
  writeJson(taxonomyPath, cyclic);
  world.ok(world.withData(["pin"]));
  let result = runTool(world.withData(["rank", "--out", join(world.dir, "out.json")]));
  assert.equal(result.status, 1);
  assert.match(result.stderr, /prerequisite cycle/);

  writeJson(taxonomyPath, TAXONOMY);
  const mapPath = join(world.data, "staple-capability-map.json");
  const map = readJson(mapPath);
  map.staples.find((s) => s.name === "Beta Gadget").requires = ["cap.beta", "cap.alpha"];
  writeJson(mapPath, map);
  world.ok(world.withData(["pin"]));
  result = runTool(world.withData(["rank", "--out", join(world.dir, "out.json")]));
  assert.equal(result.status, 1);
  assert.match(result.stderr, /requirements are not sorted/);
});

test("pin --coverage re-pins the report digest and capability version, and refuses another report type", (t) => {
  const world = buildWorld(t);
  const inputsPath = join(world.data, "inputs.json");
  const before = readJson(inputsPath);
  const fresh = join(world.dir, "fresh-report.json");
  writeJson(fresh, { ...readJson(world.report), versions: { capabilities: "test-capabilities-v2" } });
  world.ok(world.withData(["pin", "--coverage", fresh]));
  const after = readJson(inputsPath);
  assert.deepEqual(after.coverageReport, { sha256: sha256(fresh), capabilityVersion: "test-capabilities-v2" });
  assert.deepEqual({ ...after, coverageReport: null }, { ...before, coverageReport: null });

  const pinned = readFileSync(inputsPath, "utf8");
  const wrong = join(world.dir, "wrong-report.json");
  writeJson(wrong, { report_type: "selected_table_coverage" });
  const result = runTool(world.withData(["pin", "--coverage", wrong]));
  assert.equal(result.status, 1);
  assert.match(result.stderr, /not a commander catalog coverage report/);
  assert.equal(readFileSync(inputsPath, "utf8"), pinned);
});

test("deck-support writes the same extract as deck-extract", (t) => {
  const world = buildWorld(t);
  const out = join(world.dir, "deck-support.json");
  world.ok(world.withData(["deck-support", "--coverage", world.report, "--out", out]));
  assert.equal(readFileSync(out, "utf8"), readFileSync(join(world.data, "deck-support.json"), "utf8"));
});

test("deck-reseed re-resolves the decks against a new seed, or refuses a deck swap", (t) => {
  const world = buildWorld(t);
  const decksPath = join(world.data, "milestone-decks.json");
  const original = readJson(decksPath);

  // A renamed card: only the seed digest and that name change.
  const renamed = Object.values(CARD).map((c) => (c === CARD.widget ? { ...c, name: "Alpha Widget Prime" } : c));
  const second = writeSeed(world.dir, renamed);
  const secondPaths = ["--seed", second.seed, "--manifest", second.manifest, "--data", world.data];
  world.ok(["pin", ...secondPaths]);
  world.ok(["deck-reseed", ...secondPaths]);
  const reseeded = readJson(decksPath);
  assert.equal(reseeded.seedSha256, sha256(second.seed));
  const expected = structuredClone(original);
  expected.seedSha256 = reseeded.seedSha256;
  expected.decks[0].cards.find((c) => c.oracleId === CARD.widget.oracle_id).name = "Alpha Widget Prime";
  assert.deepEqual(reseeded, expected);
  world.ok(["pin", ...secondPaths]);
  world.ok(["deck", ...secondPaths, "--out", join(world.dir, "out.json")]);

  // A deck card that left the seed, and another deck's card that became banned: a deck swap,
  // refused with every problem listed and nothing written.
  const before = readFileSync(decksPath, "utf8");
  const third = writeSeed(
    world.dir,
    Object.values(CARD)
      .filter((c) => c !== CARD.relic)
      .map((c) => (c === CARD.bauble ? { ...c, legalities: { commander: "banned" } } : c)),
  );
  const thirdPaths = ["--seed", third.seed, "--manifest", third.manifest, "--data", world.data];
  world.ok(["pin", ...thirdPaths]);
  const result = runTool(["deck-reseed", ...thirdPaths]);
  assert.equal(result.status, 1);
  assert.match(result.stderr, new RegExp(`Hidden Relic \\(${CARD.relic.oracle_id}\\) no longer resolves`));
  assert.match(result.stderr, new RegExp(`holds banned cards Delta Bauble \\(${CARD.bauble.oracle_id}\\)`));
  assert.equal(readFileSync(decksPath, "utf8"), before);
});

test("a reversible print never supplies a card's facts", (t) => {
  const world = buildWorld(t);
  const decksPath = join(world.data, "milestone-decks.json");
  const supportPath = join(world.data, "staple-support.json");
  const decks = readJson(decksPath);
  const support = readJson(supportPath);

  // Scryfall's reversible shape: no top-level Oracle ID, type line, or Oracle text, and the
  // print's name doubled. It comes first in the seed, ahead of each card's ordinary print.
  const reversible = (card) => ({
    layout: "reversible_card",
    name: `${card.name} // ${card.name}`,
    edhrec_rank: card.edhrec_rank,
    card_faces: [0, 1].map(() => ({ oracle_id: card.oracle_id, name: card.name, type_line: card.type_line })),
  });
  const cards = Object.values(CARD);
  const next = writeSeed(world.dir, [...[CARD.widget, CARD.warden, CARD.relic].map(reversible), ...cards]);
  const nextPaths = ["--seed", next.seed, "--manifest", next.manifest, "--data", world.data];

  world.ok(["pin", ...nextPaths]);
  world.ok(["deck-reseed", ...nextPaths]);
  const reseeded = readJson(decksPath);
  assert.deepEqual({ ...reseeded, seedSha256: null }, { ...decks, seedSha256: null });
  const extract = join(world.dir, "staple-support.json");
  world.ok(["extract", "--seed", next.seed, "--manifest", next.manifest, "--variant", "V1", "--coverage", world.report, "--out", extract]);
  assert.deepEqual(readJson(extract).staples, support.staples);
});

test("the seed reader splits cards across chunk boundaries and inside tricky strings", (t) => {
  // 290 cards of about 2 KB each (260 nonland and 30 lands), so the gzip stream spans many chunks
  // and every card is a staple. Ranks are shuffled across the stream. Every card must come back.
  const dir = scratch(t);
  const tricky = 'braces {[ ]} "quoted" \\ backslash ';
  const cards = [];
  for (let n = 1; n <= 290; n++)
    cards.push({ oracle_id: id(1000 + n), name: `Card ${n} ${tricky}`, type_line: n <= 30 ? "Land" : "Artifact", edhrec_rank: ((n * 7919) % 290) + 1, oracle_text: tricky.repeat(60) });
  const { seed } = writeSeed(dir, cards);
  const report = join(dir, "report.json");
  writeJson(report, { report_type: "commander_catalog_coverage", versions: { capabilities: "v" }, unsupported_cards: [] });
  const out = join(dir, "support.json");
  const result = runTool(["extract", "--seed", seed, "--variant", "V1", "--coverage", report, "--out", out]);
  assert.equal(result.status, 0, result.stderr);
  const byRank = (group) =>
    cards
      .filter((c) => (c.type_line === "Land") === (group === "land"))
      .sort((a, b) => a.edhrec_rank - b.edhrec_rank)
      .map((c, i) => [c.name, group, i + 1, c.edhrec_rank]);
  assert.deepEqual(
    readJson(out).staples.map((s) => [s.name, s.group, s.position, s.seedRank]),
    [...byRank("nonland"), ...byRank("land")],
  );
});

test("an unknown mode or a bad argument is a usage error", () => {
  assert.equal(runTool(["no-such-mode"]).status, 2);
  assert.equal(runTool(["check", "--data"]).status, 2);
});
