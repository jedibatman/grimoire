import assert from "node:assert/strict";
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { spawnSync } from "node:child_process";
import test from "node:test";

import {
  formatDiagnostic,
  githubSlug,
  isSecretKey,
  parseArgs,
  runDocsCheck,
  splitKeyWords,
} from "./check_docs.mjs";
import { CANONICAL_LEGACY_ENTRIES } from "./check_openspec_governance.mjs";

const LEGACY_PATHS = new Set(CANONICAL_LEGACY_ENTRIES.map((entry) => entry.path));

// Token-shaped fixtures are assembled at runtime so this file holds no scanner-tripping literal.
const join = (...parts) => parts.join("");
const B64 = "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789";
const FIXTURE_JWT = [join("ey", "J", "hbGciOiJIUzI1NiJ9"), join("ey", "J", "zdWIiOiIxMjM0NTYifQ"), join("c2lnbmF0dXJl", "MTIzNDU2Nzg")].join(".");
const FIXTURE_GITHUB = join("gh", "p_", B64);
const FIXTURE_AWS = join("AK", "IA", "ABCDEFGHIJKLMNOP");
const FIXTURE_PEM = join("-----", "BEGIN RSA ", "PRIVATE KEY", "-----");
const USER_HOME = join("/", "Users", "/alice/", "notes.md");
const SECRET_VALUE = join("s3cr3t", "Value", "42");

function baseFiles() {
  return {
    "README.md": "# Fixture\n",
    "package.json": JSON.stringify({
      name: "fixture",
      private: true,
      scripts: { "check:docs": "node scripts/check_docs.mjs", "target:start": "node scripts/tool.mjs" },
    }),
    "pnpm-workspace.yaml": "packages:\n  - src/frontend\n",
    "src/frontend/package.json": JSON.stringify({
      name: "@grimoire/frontend",
      scripts: { build: "vite build", "contract:generate": "node gen.mjs" },
    }),
    "src/lib/mix/tasks/catalog.sync.ex": "defmodule Mix.Tasks.Catalog.Sync do\nend\n",
    "scripts/tool.mjs": "export {};\n",
  };
}

function mixExs(extras) {
  const list = extras.map((entry) => `        "${entry}"`).join(",\n");
  return `defmodule Fixture.MixProject do
  use Mix.Project

  def project do
    [app: :fixture, aliases: aliases(), docs: docs()]
  end

  defp aliases do
    [
      setup: ["deps.get"],
      "ecto.setup": ["ecto.create"]
    ]
  end

  defp docs do
    [
      main: "readme",
      extras: [
${list}
      ]
    ]
  end
end
`;
}

function currentDocsOf(files) {
  return Object.keys(files)
    .filter((file) => file === "README.md" || file === "AGENTS.md"
      || (file.startsWith("docs/") && file.endsWith(".md")))
    .filter((file) => !LEGACY_PATHS.has(file))
    .sort();
}

function git(root, ...args) {
  const result = spawnSync("git", args, { cwd: root, encoding: "utf8" });
  assert.equal(result.status, 0, result.stderr);
}

/** Creates a temporary Git repository with the given files staged and returns its root. */
function makeRepo(t, files, { extras, ignore, untracked = {} } = {}) {
  const root = mkdtempSync(path.join(tmpdir(), "check-docs-"));
  t.after(() => rmSync(root, { force: true, recursive: true }));
  const all = { ...baseFiles(), ...files };
  for (const [file, contents] of Object.entries(all)) {
    if (contents === null) delete all[file];
  }
  if (extras !== false) all["mix.exs"] = mixExs(extras ?? currentDocsOf(all));
  if (ignore) all[".gitignore"] = ignore;
  const write = (file, contents) => {
    mkdirSync(path.dirname(path.join(root, file)), { recursive: true });
    writeFileSync(path.join(root, file), contents);
  };
  for (const [file, contents] of Object.entries(all)) write(file, contents);
  git(root, "init", "-q");
  git(root, "add", "-A");
  for (const [file, contents] of Object.entries(untracked)) write(file, contents);
  return root;
}

function check(t, files, options = {}) {
  const { paths, ...repoOptions } = options;
  return runDocsCheck(makeRepo(t, files, repoOptions), { paths });
}

function byRule(diagnostics, rule) {
  return diagnostics.filter((diagnostic) => diagnostic.rule === rule);
}

function assertClean(diagnostics) {
  assert.deepEqual(diagnostics.map(formatDiagnostic), []);
}

// ---------------------------------------------------------------------------
// Links and headings

test("links: resolving files, directories, and anchors pass", (t) => {
  assertClean(check(t, {
    "README.md": "# Fixture\n\n## Quick Start\n\nSee [arch](docs/architecture.md#target-shape), [scripts](scripts/), [top](#quick-start), and [web](https://example.com).\n",
    "docs/architecture.md": "# Architecture\n\n## Target Shape\n",
  }));
});

test("links: a missing target and a missing anchor fail", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": "# Fixture\n\n[gone](docs/gone.md) and [bad](docs/architecture.md#nowhere)\n",
    "docs/architecture.md": "# Architecture\n",
  }), "links");
  assert.equal(diagnostics.length, 2);
  assert.match(diagnostics[0].message, /docs\/gone\.md/);
  assert.match(diagnostics[1].message, /#nowhere/);
});

test("links: an archived change link fails while an archive link passes", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": "# Fixture\n\n[old](openspec/changes/old-change/) and [archived](openspec/changes/archive/2026-01-01-old-change/)\n",
    "openspec/changes/archive/2026-01-01-old-change/proposal.md": "# Proposal\n",
  }), "links");
  assert.equal(diagnostics.length, 1);
  assert.match(diagnostics[0].message, /openspec\/changes\/old-change/);
});

test("links: GitHub duplicate-suffix slugs resolve and missing suffixes fail", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": "# Fixture\n\n[second](openspec/specs/demo/spec.md#notes-1) and [third](openspec/specs/demo/spec.md#notes-2)\n",
    "openspec/specs/demo/spec.md": "# Demo\n\n## Notes\n\n## Notes\n",
  }), "links");
  assert.equal(diagnostics.length, 1);
  assert.match(diagnostics[0].message, /#notes-2/);
});

test("links: slugs follow GitHub punctuation rules", () => {
  assert.equal(githubSlug("Decision 4: `docs/0` & Records!"), "decision-4-docs0--records");
  assert.equal(githubSlug("Target Identity"), "target-identity");
});

test("links: link-shaped text in fenced code and inline code is not a link", (t) => {
  assertClean(check(t, {
    "README.md": "# Fixture\n\nTemplate: `[NNNN](NNNN-....md)`\n\n```markdown\n- Superseded by: [NNNN](NNNN-....md)\n```\n",
  }));
});

test("links: a link sharing a current document's basename fails as a misroute", (t) => {
  const diagnostics = byRule(check(t, {
    "docs/architecture.md": "# Architecture\n\n[archived readme](../openspec/changes/archive/2026-01-01-x/README.md)\n",
    "openspec/changes/archive/2026-01-01-x/README.md": "# Archived\n",
  }), "links");
  assert.equal(diagnostics.length, 1);
  assert.match(diagnostics[0].message, /shares its basename/);
});

test("links: active change files are checked and archives are not", (t) => {
  const diagnostics = byRule(check(t, {
    "openspec/changes/live/design.md": "# Design\n\n[gone](../../specs/missing/spec.md)\n",
    "openspec/changes/archive/2026-01-01-done/design.md": "# Design\n\n[gone](../../specs/missing/spec.md)\n",
  }), "links");
  assert.deepEqual(diagnostics.map((diagnostic) => diagnostic.file), ["openspec/changes/live/design.md"]);
});

test("headings: a duplicate heading in one current document fails", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": "# Fixture\n\n## Setup\n\n## Setup\n",
  }), "headings");
  assert.equal(diagnostics.length, 1);
  assert.equal(diagnostics[0].line, 5);
});

test("headings: distinct headings and headings in code pass", (t) => {
  assertClean(check(t, {
    "README.md": "# Fixture\n\n## Setup\n\n```markdown\n## Setup\n```\n\n## Usage\n",
  }));
});

// ---------------------------------------------------------------------------
// Basenames and ExDoc extras

test("basenames: unique basenames listed in extras pass", (t) => {
  assertClean(check(t, {
    "docs/development/phoenix-development.md": "# Phoenix Development\n",
    "docs/operations/phoenix-operations.md": "# Phoenix Operations\n",
  }));
});

test("basenames: two current documents sharing a basename fail", (t) => {
  const diagnostics = byRule(check(t, {
    "docs/development/notes.md": "# Dev Notes\n",
    "docs/operations/notes.md": "# Ops Notes\n",
  }), "basenames");
  assert.ok(diagnostics.some((diagnostic) => /basename "notes\.md"/.test(diagnostic.message)));
  assert.ok(diagnostics.some((diagnostic) => /share a basename/.test(diagnostic.message)));
});

test("basenames: a current document missing from extras fails", (t) => {
  const diagnostics = byRule(check(t, {
    "docs/architecture.md": "# Architecture\n",
  }, { extras: ["README.md"] }), "basenames");
  assert.equal(diagnostics.length, 1);
  assert.equal(diagnostics[0].file, "mix.exs");
  assert.match(diagnostics[0].message, /docs\/architecture\.md" is missing/);
});

test("basenames: an extras entry naming a missing file fails", (t) => {
  const diagnostics = byRule(check(t, {}, { extras: ["README.md", "docs/missing.md"] }), "basenames");
  assert.equal(diagnostics.length, 1);
  assert.match(diagnostics[0].message, /docs\/missing\.md" is not a repository file/);
});

// ---------------------------------------------------------------------------
// Repository paths

test("paths: existing files and directories pass", (t) => {
  assertClean(check(t, {
    "README.md": "# Fixture\n\nSee `scripts/tool.mjs`, `scripts/`, `src/frontend/package.json:3`, and `mix.exs`.\n",
  }));
});

test("paths: a missing repository path fails", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": "# Fixture\n\nSee `scripts/missing.mjs`.\n",
  }), "paths");
  assert.equal(diagnostics.length, 1);
  assert.match(diagnostics[0].message, /scripts\/missing\.mjs/);
});

test("paths: placeholders and Elixir name/arity tokens are skipped", (t) => {
  assertClean(check(t, {
    "README.md": "# Fixture\n\n`docs/0`, `src/<feature>/x.ex`, `src/lib/**`, `scripts/${NAME}`, `docs/...`, `src/:id/x`, and `src/{a,b}`.\n",
  }));
});

test("paths: a path that exists only as an ignored file still fails", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": "# Fixture\n\nSee `src/priv/local-only.json`.\n",
  }, { ignore: "src/priv/local-only.json\n", untracked: { "src/priv/local-only.json": "{}\n" } }), "paths");
  assert.equal(diagnostics.length, 1);
});

// ---------------------------------------------------------------------------
// Commands

test("commands: project tasks, aliases, built-ins, and scripts pass", (t) => {
  assertClean(check(t, {
    "README.md": [
      "# Fixture",
      "",
      "Run `mix catalog.sync`, `mix setup`, `mix ecto.setup`, `mix test`, and `pnpm check:docs`.",
      "",
      "```bash",
      "pnpm install --frozen-lockfile && pnpm run target:start",
      "MIX_ENV=dev mix docs",
      "pnpm exec openspec validate --strict",
      "pnpm --filter @grimoire/frontend run contract:generate",
      "```",
      "",
    ].join("\n"),
  }));
});

test("commands: an unknown mix task fails", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": "# Fixture\n\n```bash\nmix catalog.reticulate\n```\n",
  }), "commands");
  assert.equal(diagnostics.length, 1);
  assert.match(diagnostics[0].message, /catalog\.reticulate/);
});

test("commands: a mix.exs alias passes and an unknown alias fails", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": "# Fixture\n\n`mix ecto.setup` and `mix ecto.teardown`\n",
  }), "commands");
  assert.equal(diagnostics.length, 1);
  assert.match(diagnostics[0].message, /ecto\.teardown/);
});

test("commands: pnpm --filter checks the workspace package's scripts", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": [
      "# Fixture",
      "",
      "`pnpm --filter @grimoire/frontend build`",
      "`pnpm --filter @grimoire/frontend run nope`",
      "`pnpm --filter @grimoire/missing run build`",
      "`pnpm target:stop`",
      "",
    ].join("\n"),
  }), "commands");
  assert.deepEqual(diagnostics.map((diagnostic) => diagnostic.line), [4, 5, 6]);
});

test("commands: placeholders and prose outside code are ignored", (t) => {
  assertClean(check(t, {
    "README.md": "# Fixture\n\nRun mix tasks or pnpm scripts. `mix <task>` and `pnpm run <script>`.\n",
  }));
});

// ---------------------------------------------------------------------------
// Retired corpus

test("retired corpus: post-M002, M4.S0, and retired paths are matched", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": "# Fixture\n\nThis is post-M002 work from M4.S0.\n\nSee docs/planning and the owner-plan.\n",
  }), "retired-corpus");
  assert.deepEqual(diagnostics.map((diagnostic) => diagnostic.message).sort(), [
    'retired milestone token "M002"',
    'retired milestone token "M4.S0"',
    'retired planning reference "docs/planning"',
    'retired planning reference "owner-plan"',
  ]);
});

test("retired corpus: prose about owner plans and lookalike tokens pass", (t) => {
  assertClean(check(t, {
    "README.md": "# Fixture\n\nDo not create a bespoke owner plan. HM002 and M0021 are not milestones.\n",
  }));
});

test("retired corpus: legacy paths are skipped only while present", (t) => {
  const legacy = "docs/catalog-source-roadmap.md";
  assert.ok(LEGACY_PATHS.has(legacy));
  const present = check(t, { [legacy]: "# Roadmap\n\nSee M001 and docs/planning.\n" });
  assertClean(present);

  const absent = byRule(check(t, {
    "docs/architecture.md": "# Architecture\n\nSee M001.\n",
  }), "retired-corpus");
  assert.equal(absent.length, 1);
  assert.equal(absent[0].file, "docs/architecture.md");
});

// ---------------------------------------------------------------------------
// Decision records

function record(number, { status = "Accepted", current = "Current", body = "", superseded = "" } = {}) {
  return [
    `# ${number}. Example Decision`,
    "",
    `- Status: ${status}`,
    `- Current state: ${current}`,
    "- Date: 2026-11-13",
    superseded,
    "",
    "## Context",
    "",
    "## Decision",
    "",
    "## Consequences",
    body,
    "",
  ].join("\n");
}

function decisionIndex(rows) {
  return [
    "# Decision Index",
    "",
    "| Record | Status | Current state |",
    "| --- | --- | --- |",
    ...rows,
    "",
  ].join("\n");
}

test("decision records: a valid set with allowed links passes", (t) => {
  assertClean(check(t, {
    "docs/decisions/decision-index.md": decisionIndex([
      "| [0001](0001-first-choice.md) | Accepted | Current |",
      "| [0002](0002-second-choice.md) | Accepted | Not current |",
      "| [0003](0003-third-choice.md) | Superseded | Superseded |",
    ]),
    "docs/decisions/0001-first-choice.md": record("0001", {
      body: [
        "",
        "See [spec](../../openspec/specs/demo/spec.md), [archive](../../openspec/changes/archive/2026-01-01-done/),",
        "[record](0002-second-choice.md), [index](decision-index.md), [context](#context), and [source](https://example.com).",
      ].join("\n"),
    }),
    "docs/decisions/0002-second-choice.md": `${record("0002", { current: "Not current" })}\n## Becomes Current When\n`,
    "docs/decisions/0003-third-choice.md": record("0003", {
      status: "Superseded",
      current: "Superseded",
      superseded: "- Superseded by: [0001](0001-first-choice.md)",
    }),
    "openspec/specs/demo/spec.md": "# Demo\n",
    "openspec/changes/archive/2026-01-01-done/proposal.md": "# Proposal\n",
  }));
});

test("decision records: a superseded record with a broken successor link fails", (t) => {
  const diagnostics = check(t, {
    "docs/decisions/decision-index.md": decisionIndex(["| [0001](0001-old-choice.md) | Superseded | Superseded |"]),
    "docs/decisions/0001-old-choice.md": record("0001", {
      status: "Superseded",
      current: "Superseded",
      superseded: "- Superseded by: [0002](0002-new-choice.md)",
    }),
  });
  assert.ok(byRule(diagnostics, "decision-records").some((diagnostic) => /Superseded by/.test(diagnostic.message)));
  assert.equal(byRule(diagnostics, "links").length, 1);
});

test("decision records: an in-file anchor with no matching heading fails", (t) => {
  const diagnostics = check(t, {
    "docs/decisions/decision-index.md": decisionIndex(["| [0001](0001-choice.md) | Accepted | Current |"]),
    "docs/decisions/0001-choice.md": record("0001", { body: "\nSee [missing](#nowhere).\n" }),
  });
  assert.equal(byRule(diagnostics, "links").length, 1);
  assert.equal(byRule(diagnostics, "decision-records").length, 0);
});

test("decision records: links outside the allow-list fail", (t) => {
  const diagnostics = byRule(check(t, {
    "docs/decisions/decision-index.md": decisionIndex(["| [0001](0001-choice.md) | Accepted | Current |"]),
    "docs/decisions/0001-choice.md": record("0001", {
      body: [
        "",
        "[change](../../openspec/changes/live/proposal.md)",
        "[readme](../../README.md)",
        "[guide](../development/phoenix-development.md)",
        "[script](../../scripts/tool.mjs)",
      ].join("\n"),
    }),
    "openspec/changes/live/proposal.md": "# Proposal\n",
    "docs/development/phoenix-development.md": "# Phoenix Development\n",
  }), "decision-records");
  assert.equal(diagnostics.length, 4);
  for (const diagnostic of diagnostics) assert.match(diagnostic.message, /allow-list/);
});

test("decision records: metadata, numbering, and index drift fail", (t) => {
  const diagnostics = byRule(check(t, {
    "docs/decisions/decision-index.md": decisionIndex([
      "| [0001](0001-choice.md) | Accepted | Not current |",
      "| [0009](0009-ghost.md) | Accepted | Current |",
    ]),
    "docs/decisions/0001-choice.md": record("0001"),
    "docs/decisions/0002-pending.md": record("0002", { current: "Not current" }),
    "docs/decisions/0003-numbering.md": record("0004", { status: "Proposed" }),
    "docs/decisions/notes.md": "# Notes\n",
  }), "decision-records");
  const messages = diagnostics.map((diagnostic) => diagnostic.message).join("\n");
  assert.match(messages, /Becomes Current When/);
  assert.match(messages, /title must be "# 0003\. Title"/);
  assert.match(messages, /Status must be Accepted or Superseded/);
  assert.match(messages, /unexpected file/);
  assert.match(messages, /0001-choice\.md disagrees/);
  assert.match(messages, /0002-pending\.md is not listed/);
  assert.match(messages, /lists docs\/decisions\/0009-ghost\.md/);
});

// ---------------------------------------------------------------------------
// Machine-local paths

test("machine-local paths: user-home paths and file URLs fail", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": `# Fixture\n\nSee ${USER_HOME}.\n\nOpen file:///tmp/x.\n\nOpen ${join("file:", "//C:/x")}.\n`,
    "openspec/changes/archive/2026-01-01-done/notes.json": `{"path": "${USER_HOME}"}\n`,
  }), "machine-local-paths");
  assert.equal(diagnostics.length, 4);
  assert.ok(diagnostics.some((diagnostic) => diagnostic.file.startsWith("openspec/changes/archive/")));
});

test("machine-local paths: home-relative and URL paths pass", (t) => {
  assertClean(check(t, {
    "README.md": "# Fixture\n\nUse `~/.cache/grimoire/catalog`, https://example.com/Users/list, and file://server/share.\n",
  }));
});

// ---------------------------------------------------------------------------
// Secret grammar

test("secret grammar: key splitting follows separators, case, and acronyms", () => {
  assert.deepEqual(splitKeyWords("Target__Identity__ClientSecret"), ["Target", "Identity", "Client", "Secret"]);
  assert.deepEqual(splitKeyWords("APIKey"), ["API", "Key"]);
  for (const key of ["CLIENT_SECRET", "access_token", "Password", "ClientSecret", "accessToken", "refreshToken",
    "dbPassword", "apiKey", "Section__ClientSecret", "Target__Identity__ClientSecret", "APIKey"]) {
    assert.equal(isSecretKey(key), true, key);
  }
  for (const key of ["tokenCount", "oauth_tokens", "secretBearingRecordFamilyCountCompared", "password_hash"]) {
    assert.equal(isSecretKey(key), false, key);
  }
});

test("secret grammar: non-secret data and listed defaults are not flagged", (t) => {
  assertClean(check(t, {
    "README.md": [
      "# Fixture",
      "",
      "```json",
      '{"tokenCount": 0, "oauth_tokens": 2, "secretBearingRecordFamilyCountCompared": 5}',
      "```",
      "",
      "Connection: `Host=db;Password=postgres` and `ecto://postgres:postgres@host/db`.",
      "Module `Grimoire.Server.Features` is not a JWT.",
      "Placeholders: `CLIENT_SECRET=<client-secret>`, `password: ${DB_PASSWORD}`, `apiKey: REDACTED`, `TOKEN=******`.",
      "Prose line Password: must be set by the operator.",
      "",
    ].join("\n"),
  }));
});

test("secret grammar: credentials under camelCase, PascalCase, and sectioned keys are flagged", (t) => {
  const keys = ["ClientSecret", "accessToken", "refreshToken", "dbPassword", "apiKey",
    "Section__ClientSecret", "Target__Identity__ClientSecret"];
  const diagnostics = byRule(check(t, {
    "openspec/changes/live/notes.json": `${keys.map((key) => `{"${key}": "${SECRET_VALUE}"}`).join("\n")}\n`,
  }), "secrets");
  assert.equal(diagnostics.length, keys.length);
});

test("secret grammar: shell defaults, URL credentials, and quoted client secrets are flagged", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": [
      "# Fixture",
      "",
      "```yaml",
      `POSTGRES_PASSWORD: \${GRIMOIRE_DB_PASSWORD:-${SECRET_VALUE}}`,
      `DATABASE_URL: postgres://app:${SECRET_VALUE}@db/app`,
      `client_secret: "${SECRET_VALUE}"`,
      "```",
      "",
    ].join("\n"),
  }), "secrets");
  assert.deepEqual(diagnostics.map((diagnostic) => diagnostic.line), [4, 5, 6]);
});

test("secret grammar: values shorter than six characters are not flagged", (t) => {
  const diagnostics = byRule(check(t, {
    "openspec/changes/live/notes.yaml": 'password: "abc12"\nsecret: "abc123"\n',
  }), "secrets");
  assert.deepEqual(diagnostics.map((diagnostic) => diagnostic.line), [2]);
});

test("secret grammar: known token formats are flagged", (t) => {
  const diagnostics = byRule(check(t, {
    "openspec/changes/live/notes.md": `# Notes\n\n${FIXTURE_JWT}\n${FIXTURE_GITHUB}\n${FIXTURE_AWS}\n${FIXTURE_PEM}\n`,
  }), "secrets");
  assert.deepEqual(diagnostics.map((diagnostic) => diagnostic.message), [
    "JWT (value masked)",
    "GitHub token (value masked)",
    "AWS access key ID (value masked)",
    "PEM private key (value masked)",
  ]);
});

test("secret grammar: diagnostics mask the value", (t) => {
  const diagnostics = check(t, {
    "README.md": `# Fixture\n\n\`CLIENT_SECRET=${SECRET_VALUE}\` and ${FIXTURE_JWT}\n`,
  });
  assert.equal(byRule(diagnostics, "secrets").length, 2);
  for (const line of diagnostics.map(formatDiagnostic)) {
    assert.ok(!line.includes(SECRET_VALUE));
    assert.ok(!line.includes(FIXTURE_JWT));
  }
});

// ---------------------------------------------------------------------------
// Review fixes (Task 2.6)

test("secret grammar: a YAML shell default is flagged when only the enclosing key matches", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": `# Fixture\n\n\`\`\`yaml\nCLIENT_SECRET: \${IDENTITY_VALUE:-${SECRET_VALUE}}\nCLIENT_SECRET: \${IDENTITY_VALUE:-postgres}\n\`\`\`\n`,
  }), "secrets");
  assert.deepEqual(diagnostics.map((diagnostic) => diagnostic.line), [4]);
});

test("secret grammar: a YAML-form assignment inside inline code is flagged", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": `# Fixture\n\nSet \`client_secret: ${SECRET_VALUE}\` locally.\n`,
  }), "secrets");
  assert.equal(diagnostics.length, 1);
});

test("secret grammar: unquoted YAML-form prose in Markdown is not flagged", (t) => {
  assertClean(check(t, {
    "README.md": "# Fixture\n\n### Client Secret: Rotation\n\n- Password: Accepted\n- Token: Rotated\n",
  }));
});

test("secret grammar: quoted and KEY=value forms still apply in Markdown prose", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": `# Fixture\n\n- Password: "${SECRET_VALUE}"\n- Export CLIENT_SECRET=${SECRET_VALUE} first.\n`,
  }), "secrets");
  assert.deepEqual(diagnostics.map((diagnostic) => diagnostic.line), [3, 4]);
});

test("secret grammar: unquoted YAML values in YAML files are flagged anywhere", (t) => {
  const diagnostics = byRule(check(t, {
    "openspec/changes/live/notes.yaml": `password: ${SECRET_VALUE}\n`,
  }), "secrets");
  assert.equal(diagnostics.length, 1);
});

test("secret grammar: Slack and OpenAI-style token formats are flagged", (t) => {
  const slack = join("xo", "xb-", "1234567890-abcdefghij");
  const openai = join("s", "k-proj-", B64);
  const diagnostics = byRule(check(t, {
    "openspec/changes/live/notes.md": `# Notes\n\n${slack}\n${openai}\n`,
  }), "secrets");
  assert.deepEqual(diagnostics.map((diagnostic) => diagnostic.message), [
    "Slack token (value masked)",
    "OpenAI-style secret key (value masked)",
  ]);
});

test("machine-local paths: Linux home, Windows profile, temp roots, and bare homes are flagged once each", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": [
      "# Fixture",
      "",
      `See ${join("/", "home", "/bob/", "repo")}.`,
      `See ${join("C:", "/", "Users", "/carol/", "repo")}.`,
      `See ${join("/", "var", "/folders/", "xy/T/tmp")}.`,
      `Home is ${join("/", "Users", "/alice")}`,
      `Home is (${join("/", "home", "/bob")}).`,
      "",
    ].join("\n"),
  }), "machine-local-paths");
  assert.deepEqual(diagnostics.map((diagnostic) => [diagnostic.line, diagnostic.message]), [
    [3, "Linux home absolute path"],
    [4, "Windows user profile absolute path"],
    [5, "macOS per-user temp root absolute path"],
    [6, "macOS user home absolute path"],
    [7, "Linux home absolute path"],
  ]);
});

test("commands: pnpm and mix count only in command position", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": [
      "# Fixture",
      "",
      "```text",
      "Phoenix mix tasks live under src/lib/mix/tasks and pnpm scripts in package.json.",
      "```",
      "",
      "```bash",
      "$ mix nope.one",
      "MIX_ENV=dev mix nope.two",
      "cd src && pnpm nope-three",
      "```",
      "",
      "`mix nope.four`",
      "",
    ].join("\n"),
  }), "commands");
  assert.deepEqual(diagnostics.map((diagnostic) => diagnostic.line), [8, 9, 10, 13]);
});

test("commands: --filter=pkg is supported and other leading flags are unsupported", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": "# Fixture\n\n`pnpm --filter=@grimoire/frontend run build` and `pnpm -r build`\n",
  }), "commands");
  assert.equal(diagnostics.length, 1);
  assert.match(diagnostics[0].message, /unsupported pnpm flag "-r"/);
});

test("links: setext headings are anchors", (t) => {
  assertClean(check(t, {
    "README.md": "Fixture\n=======\n\nQuick Start\n-----------\n\n[start](#quick-start) and [top](#fixture)\n",
  }));
});

test("links: link text with nested brackets and HTML hrefs are checked", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": '# Fixture\n\n[see [the] guide](docs/gone.md)\n\n<a href="docs/missing.md">missing</a>\n',
  }), "links");
  assert.deepEqual(diagnostics.map((diagnostic) => diagnostic.line), [3, 5]);
});

test("decision records: only https external links are allowed", (t) => {
  const diagnostics = byRule(check(t, {
    "docs/decisions/decision-index.md": decisionIndex(["| [0001](0001-choice.md) | Accepted | Current |"]),
    "docs/decisions/0001-choice.md": record("0001", { body: "\n[secure](https://example.com) and [plain](http://example.com)\n" }),
  }), "decision-records");
  assert.equal(diagnostics.length, 1);
  assert.match(diagnostics[0].message, /http:\/\/example\.com/);
});

test("decision records: index columns are compared by position", (t) => {
  const diagnostics = byRule(check(t, {
    "docs/decisions/decision-index.md": decisionIndex(["| [0001](0001-choice.md) | Current | Accepted |"]),
    "docs/decisions/0001-choice.md": record("0001"),
  }), "decision-records");
  assert.equal(diagnostics.length, 1);
  assert.match(diagnostics[0].message, /disagrees/);
});

test("decision records: a combined Status / Current state column is split on the slash", (t) => {
  assertClean(check(t, {
    "docs/decisions/decision-index.md": [
      "# Decision Index",
      "",
      "| Record | Status / Current state |",
      "| --- | --- |",
      "| [0001](0001-choice.md) | Accepted / Not current |",
      "",
    ].join("\n"),
    "docs/decisions/0001-choice.md": `${record("0001", { current: "Not current" })}\n## Becomes Current When\n`,
  }));
});

test("decision records: rows are keyed by their first record link only", (t) => {
  assertClean(check(t, {
    "docs/decisions/decision-index.md": [
      "# Decision Index",
      "",
      "| Record | Status | Current state | Notes |",
      "| --- | --- | --- | --- |",
      "| [0001](0001-old-choice.md) | Superseded | Superseded | Replaced by [0002](0002-new-choice.md) |",
      "| [0002](0002-new-choice.md) | Accepted | Current | Supersedes [0001](0001-old-choice.md) |",
      "",
    ].join("\n"),
    "docs/decisions/0001-old-choice.md": record("0001", {
      status: "Superseded",
      current: "Superseded",
      superseded: "- Superseded by: [0002](0002-new-choice.md)",
    }),
    "docs/decisions/0002-new-choice.md": record("0002"),
  }));
});

test("--paths docs/decisions/ reports a missing decision index", (t) => {
  const diagnostics = check(t, {
    "docs/decisions/0001-choice.md": record("0001"),
  }, { paths: ["docs/decisions/"] });
  assert.deepEqual(diagnostics.map((diagnostic) => [diagnostic.file, diagnostic.message]), [
    ["docs/decisions/decision-index.md", "the decision index is missing"],
  ]);
});

test("diagnostics sort by code unit, not locale", (t) => {
  const diagnostics = check(t, {
    "README.md": "# Fixture\n\n[gone](docs/gone.md)\n",
    "docs/architecture.md": "# Architecture\n\n[gone](gone.md)\n",
  });
  assert.deepEqual(diagnostics.map((diagnostic) => diagnostic.file), ["README.md", "docs/architecture.md"]);
});

// ---------------------------------------------------------------------------
// Review fixes, round 2 (Task 2.6)

test("machine-local paths: PATH-style and whitespace-ended homes are flagged; drive letters stay Windows", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": [
      "# Fixture",
      "",
      `\`PATH=$PATH:${join("/", "Users", "/bob/", "bin")}\``,
      `\`PATH=$PATH:${join("/", "home", "/bob/", "bin")}\``,
      `\`cd ${join("/", "Users", "/bob")} && ls\``,
      `\`HOME=${join("/", "Users", "/bob")} npm test\``,
      `\`${join("C:", "/", "Users", "/carol/", "repo")}\``,
      "",
    ].join("\n"),
  }), "machine-local-paths");
  assert.deepEqual(diagnostics.map((diagnostic) => [diagnostic.line, diagnostic.message]), [
    [3, "macOS user home absolute path"],
    [4, "Linux home absolute path"],
    [5, "macOS user home absolute path"],
    [6, "macOS user home absolute path"],
    [7, "Windows user profile absolute path"],
  ]);
});

test("secret grammar: shell defaults apply in Markdown prose", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": `# Fixture\n\n- CLIENT_SECRET: \${IDENTITY_VALUE:-${SECRET_VALUE}}\n`,
  }), "secrets");
  assert.equal(diagnostics.length, 1);
});

test("secret grammar: indented code blocks and YAML front matter count as code", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": [
      "---",
      `password: ${SECRET_VALUE}`,
      "---",
      "# Fixture",
      "",
      "Example:",
      "",
      `    client_secret: ${SECRET_VALUE}`,
      "",
      "- Item",
      "    - Password: Accepted",
      "",
    ].join("\n"),
  }), "secrets");
  assert.deepEqual(diagnostics.map((diagnostic) => diagnostic.line), [2, 8]);
});

test("commands: docker compose exec and run put the inner command in command position", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": [
      "# Fixture",
      "",
      "```bash",
      "docker compose run --rm web mix nope.five",
      "docker compose --profile e2e run --rm -e MIX_ENV=test web mix catalog.sync",
      "docker compose exec -T web pnpm nope-six",
      "```",
      "",
    ].join("\n"),
  }), "commands");
  assert.deepEqual(diagnostics.map((diagnostic) => diagnostic.line), [4, 6]);
});

test("decision records: a duplicate index row for the same record fails", (t) => {
  const diagnostics = byRule(check(t, {
    "docs/decisions/decision-index.md": decisionIndex([
      "| [0001](0001-choice.md) | Accepted | Current |",
      "| [0001](0001-choice.md) | Accepted | Current |",
    ]),
    "docs/decisions/0001-choice.md": record("0001"),
  }), "decision-records");
  assert.equal(diagnostics.length, 1);
  assert.match(diagnostics[0].message, /more than once/);
});

// ---------------------------------------------------------------------------
// Review nits, round 3 (Task 2.6)

test("front matter needs a YAML key after the opening rule; a leading horizontal rule hides nothing", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": "---\n\n# Fixture\n\n[gone](docs/gone.md)\n\n---\n",
  }), "links");
  assert.equal(diagnostics.length, 1);
  assert.equal(diagnostics[0].line, 5);
});

test("commands: docker compose flag values, env prefixes, and docker-compose are parsed", (t) => {
  const diagnostics = byRule(check(t, {
    "README.md": [
      "# Fixture",
      "",
      "```bash",
      "docker compose run --rm -w /app -u 1000 web mix nope.seven",
      "docker-compose exec web env MIX_ENV=test mix nope.eight",
      "docker compose run --workdir /app --user app web mix catalog.sync",
      "docker-compose run --rm web env MIX_ENV=test mix catalog.sync",
      "```",
      "",
    ].join("\n"),
  }), "commands");
  assert.deepEqual(diagnostics.map((diagnostic) => diagnostic.line), [4, 5]);
});

test("indented code blocks yield no links, anchors, or commands", (t) => {
  assertClean(check(t, {
    "README.md": [
      "# Fixture",
      "",
      "Example:",
      "",
      "    [gone](docs/gone.md) and `mix nope.nine` and `scripts/missing.mjs`",
      "    Not A Heading",
      "",
      "[top](#fixture)",
      "",
    ].join("\n"),
  }));
});

// ---------------------------------------------------------------------------
// Options

test("--paths reports only diagnostics under the given prefixes", (t) => {
  const files = {
    "README.md": "# Fixture\n\n[gone](docs/gone.md)\n",
    "docs/decisions/decision-index.md": decisionIndex(["| [0001](0001-choice.md) | Accepted | Current |"]),
    "docs/decisions/0001-choice.md": record("0001", { body: "\n[gone](../gone.md)\n" }),
  };
  const filtered = check(t, files, { paths: ["docs/decisions/"] });
  assert.ok(filtered.length > 0);
  assert.ok(filtered.every((diagnostic) => diagnostic.file.startsWith("docs/decisions/")));
});

test("parseArgs accepts --paths prefixes and rejects unknown arguments", () => {
  assert.deepEqual(parseArgs(["--paths", "./docs/development/", "docs/operations/"]), {
    paths: ["docs/development/", "docs/operations/"],
  });
  assert.deepEqual(parseArgs([]), { paths: [] });
  assert.throws(() => parseArgs(["--fix"]), /unknown argument/);
  assert.throws(() => parseArgs(["--paths"]), /at least one/);
});
