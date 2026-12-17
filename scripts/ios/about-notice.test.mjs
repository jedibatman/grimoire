// The iPhone app's About notices match the README (design, Decision 12, and the
// `ios-application` requirement "Data And Trademark Notices In The App"): the Fan Content
// Policy notice and the Scryfall non-endorsement sentence in AboutNotice.swift equal the
// README's "Data And Trademarks" ones, ignoring Markdown link syntax, and the app's Scryfall
// and Wizards notices name the bundled symbol images and set symbols (change
// add-ios-symbol-and-print-images, Global Constraints, "App Strings"). The edited-copy cases
// run the check on a scratch copy of the two files, so no case touches the committed tree.
import assert from "node:assert/strict";
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { after, describe, test } from "node:test";
import { fileURLToPath } from "node:url";

const REPOSITORY_ROOT = fileURLToPath(new URL("../..", import.meta.url));
const README_FILE = "README.md";
const NOTICE_FILE = "src/ios/Grimoire/Settings/AboutNotice.swift";

// `[text](url)` becomes `text`.
function withoutLinks(text) {
  return text.replace(/\[([^\]]*)\]\([^)]*\)/g, "$1");
}

// The sentence of `text` that says Grimoire is not endorsed by Scryfall, or null.
function nonEndorsementSentence(text) {
  return withoutLinks(text).split(/(?<=\.)\s+/).find((sentence) => /endorsed by Scryfall/.test(sentence)) ?? null;
}

// The README's "Data And Trademarks" bullet whose bold lead is `lead`, without the lead.
function readmeBullet(readme, lead) {
  const section = /^## Data And Trademarks\n([\s\S]*?)(?=^## |(?![\s\S]))/m.exec(readme)?.[1] ?? "";
  const prefix = `- **${lead}** `;
  const line = section.split("\n").find((candidate) => candidate.startsWith(prefix));
  return line === undefined ? null : line.slice(prefix.length);
}

// The one-line string constants of AboutNotice.swift, by name.
function swiftConstants(swift) {
  const constants = new Map();
  for (const match of swift.matchAll(/^\s*static let (\w+) = "((?:[^"\\\n]|\\.)*)"\s*$/gm)) {
    constants.set(match[1], match[2].replace(/\\(.)/g, "$1"));
  }
  return constants;
}

// Every difference between the two files' notices; empty when they match.
export function checkAboutNotice(root) {
  const readme = readFileSync(path.join(root, README_FILE), "utf8");
  const constants = swiftConstants(readFileSync(path.join(root, NOTICE_FILE), "utf8"));
  const problems = [];

  const readmePolicy = readmeBullet(readme, "Fan Content Policy.");
  const appPolicy = constants.get("fanContentPolicy");
  if (readmePolicy === null) problems.push(`${README_FILE} has no Fan Content Policy notice.`);
  if (appPolicy === undefined) problems.push(`${NOTICE_FILE} has no fanContentPolicy notice.`);
  if (readmePolicy !== null && appPolicy !== undefined && withoutLinks(readmePolicy) !== withoutLinks(appPolicy)) {
    problems.push(`The Fan Content Policy notice in ${NOTICE_FILE} differs from ${README_FILE}'s.`);
  }

  const scryfallBullet = readmeBullet(readme, "Scryfall data.");
  const readmeSentence = scryfallBullet === null ? null : nonEndorsementSentence(scryfallBullet);
  const appNotice = constants.get("scryfall");
  const appSentence = appNotice === undefined ? null : nonEndorsementSentence(appNotice);
  if (readmeSentence === null) problems.push(`${README_FILE} has no Scryfall non-endorsement sentence.`);
  if (appSentence === null) problems.push(`${NOTICE_FILE} has no Scryfall non-endorsement sentence.`);
  if (readmeSentence !== null && appSentence !== null && readmeSentence !== appSentence) {
    problems.push(`The Scryfall non-endorsement sentence in ${NOTICE_FILE} differs from ${README_FILE}'s.`);
  }
  return problems;
}

const README = readFileSync(path.join(REPOSITORY_ROOT, README_FILE), "utf8");
const NOTICE = readFileSync(path.join(REPOSITORY_ROOT, NOTICE_FILE), "utf8");
const scratch = mkdtempSync(path.join(tmpdir(), "grimoire-about-notice-test-"));
after(() => rmSync(scratch, { recursive: true, force: true }));
let roots = 0;

// A scratch root holding copies of the two files, each edited by its function.
function editedCopy({ readme = (text) => text, notice = (text) => text } = {}) {
  roots += 1;
  const root = path.join(scratch, `root-${roots}`);
  mkdirSync(path.join(root, path.dirname(NOTICE_FILE)), { recursive: true });
  writeFileSync(path.join(root, README_FILE), readme(README));
  writeFileSync(path.join(root, NOTICE_FILE), notice(NOTICE));
  return root;
}

// Replaces exactly one occurrence of `from`, so an edit cannot silently miss.
function replaceOnce(text, from, to) {
  assert.equal(text.split(from).length, 2, `expected one "${from}"`);
  return text.replace(from, to);
}

describe("about notice", () => {
  test("the committed notices match the README", () => {
    assert.deepEqual(checkAboutNotice(REPOSITORY_ROOT), []);
  });

  test("an unedited copy matches", () => {
    assert.deepEqual(checkAboutNotice(editedCopy()), []);
  });

  test("a changed README Fan Content Policy notice fails", () => {
    const root = editedCopy({ readme: (text) => replaceOnce(text, "Not approved/endorsed by Wizards.", "Not endorsed by Wizards.") });
    assert.deepEqual(checkAboutNotice(root), [`The Fan Content Policy notice in ${NOTICE_FILE} differs from ${README_FILE}'s.`]);
  });

  test("a changed app Fan Content Policy notice fails", () => {
    const root = editedCopy({ notice: (text) => replaceOnce(text, "©Wizards of the Coast LLC.", "© Wizards of the Coast LLC.") });
    assert.deepEqual(checkAboutNotice(root), [`The Fan Content Policy notice in ${NOTICE_FILE} differs from ${README_FILE}'s.`]);
  });

  test("a changed README Scryfall non-endorsement sentence fails", () => {
    const root = editedCopy({
      readme: (text) => replaceOnce(text, "Grimoire is not produced by or endorsed by Scryfall.", "Grimoire is not endorsed by Scryfall."),
    });
    assert.deepEqual(checkAboutNotice(root), [
      `The Scryfall non-endorsement sentence in ${NOTICE_FILE} differs from ${README_FILE}'s.`,
    ]);
  });

  test("a changed app Scryfall non-endorsement sentence fails", () => {
    const root = editedCopy({
      notice: (text) => replaceOnce(text, "not produced by or endorsed by Scryfall", "not produced or endorsed by Scryfall"),
    });
    assert.deepEqual(checkAboutNotice(root), [
      `The Scryfall non-endorsement sentence in ${NOTICE_FILE} differs from ${README_FILE}'s.`,
    ]);
  });

  test("Markdown link syntax is ignored", () => {
    const root = editedCopy({
      readme: (text) => replaceOnce(text, "[Fan Content Policy](https://company.wizards.com/en/legal/fancontentpolicy)", "Fan Content Policy"),
      notice: (text) => replaceOnce(text, "[Scryfall](https://scryfall.com)", "Scryfall"),
    });
    assert.deepEqual(checkAboutNotice(root), []);
  });

  test("the notices' other text is not compared", () => {
    const root = editedCopy({ notice: (text) => replaceOnce(text, "Card images load from Scryfall when you view them. ", "") });
    assert.deepEqual(checkAboutNotice(root), []);
  });

  test("the app's notices name the bundled symbol images and set symbols", () => {
    const constants = swiftConstants(NOTICE);
    assert.match(
      withoutLinks(constants.get("scryfall") ?? ""),
      /^Card data and prices, and the mana and set symbol images bundled in the app, come from Scryfall\./,
    );
    assert.match(constants.get("wizards") ?? "", /\bmana symbols, set symbols, and other game content belong to Wizards of the Coast\./);
  });

  test("a missing notice fails and names it", () => {
    const root = editedCopy({
      readme: (text) => replaceOnce(text, "- **Fan Content Policy.** ", "- **Fan content.** "),
      notice: (text) => replaceOnce(text, "static let scryfall = ", "static let scryfallData = "),
    });
    assert.deepEqual(checkAboutNotice(root), [
      `${README_FILE} has no Fan Content Policy notice.`,
      `${NOTICE_FILE} has no Scryfall non-endorsement sentence.`,
    ]);
  });
});
