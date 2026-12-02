// The playtest resource fixture: the SQL it runs, the checks on what that SQL reports, the
// ingest files and where they go, and the deck requests. Pure apart from reading the fixture
// files; unit-tested in ../playtest-perf.test.mjs.
//
// Every fixture user owns `fixture.decksPerUser` (4) Commander decks, each the seed commander
// Caelorna, Coral Tyrant and `fixture.mainboardIslands` (99) copies of Island, built through
// /app-api/decks from Oracle identifiers: create, designate the commander, put the Islands. The
// first deck is the human deck and the other three are its opponents. Caelorna is a vanilla
// mono-blue legendary creature from the committed seed, which compiled support covers
// (src/catalog-seed/mtg/rules_support_manifest.jsonl); the run reads its catalog row and writes
// no catalog row.
import { readFileSync } from 'node:fs'
import { join } from 'node:path'

import { IMPORT_DIRECTORY, IMPORT_MOUNT_PATH } from '../../../stack/stack.mjs'
import { quoteLiteral } from '../../lib/docker.mjs'
import { PLAYTEST_PERF_DIRECTORY } from './plan.mjs'

/** The seed commander's Oracle identifier and name; fixture.sql checks its row exists. */
export const COMMANDER_ID = '4bbc5df9-60d7-46c1-8856-91c9c74abf18'
export const COMMANDER_NAME = 'Caelorna, Coral Tyrant'
export const DECK_FORMAT = 'commander'
export const DECKS_PREFIX = '/app-api/decks'

/** The subdirectory of the host import directory the ingest files are copied into. */
export const IMPORT_SUBDIRECTORY = 'playtest-perf'
export const RULES_FILE = 'rules.txt'
export const BANLIST_FILE = 'banlist.json'
/** The `rules-ingest` arguments besides `--file`. */
export const RULES_ARGUMENTS = Object.freeze(['--rules-version', 'playtest-perf-1', '--effective-date', '2026-01-01'])

export function readFixtureFile(name) {
  return readFileSync(join(PLAYTEST_PERF_DIRECTORY, name), 'utf8')
}

/** The lowercased name banlist.json bans; the ingest resolves it by `lower(name)`. */
export function bannedNameKey(banlist) {
  const entries = banlist?.entries ?? []
  if (entries.length !== 1 || typeof entries[0]?.sourceName !== 'string') {
    throw new Error('banlist.json must hold exactly one entry with a sourceName.')
  }
  return entries[0].sourceName.toLowerCase()
}

/** fixture.sql with its placeholders filled. */
export function stateQuery(sql, banlist) {
  return sql
    .replaceAll(':commander_id', `${quoteLiteral(COMMANDER_ID)}::uuid`)
    .replaceAll(':commander_name', quoteLiteral(COMMANDER_NAME))
    .replaceAll(':banned_name_key', quoteLiteral(bannedNameKey(banlist)))
}

/** The single JSON line fixture.sql prints, parsed. */
export function parseState(output) {
  const lines = String(output)
    .split('\n')
    .filter((line) => line.trim() !== '')
  if (lines.length !== 1) {
    throw new Error(`The fixture query printed ${String(lines.length)} lines, expected 1.`)
  }
  return JSON.parse(lines[0])
}

/**
 * What the run must write, from the parsed state: `{ islandId, ingestRules, ingestBanlist }`.
 * Throws when the catalog cannot hold the fixture: not exactly one Island, not exactly one
 * row of the seed commander, or a banlist name that would not resolve to exactly one card.
 */
export function fixtureNeeds(state) {
  const islands = state?.islands ?? []
  if (islands.length !== 1) {
    throw new Error(`The catalog holds ${String(islands.length)} Oracle cards named Island, expected 1; bootstrap the committed seed first.`)
  }
  const commanders = state.commanders ?? []
  if (commanders.length !== 1) {
    throw new Error(
      `The catalog holds ${String(commanders.length)} Oracle cards ${COMMANDER_ID} named ${COMMANDER_NAME}, expected 1; bootstrap the committed seed first.`,
    )
  }
  const needs = {
    islandId: islands[0],
    ingestRules: Number(state.completedRulesets) === 0,
    ingestBanlist: Number(state.completedBanlists) === 0,
  }
  if (needs.ingestBanlist && Number(state.bannedNameMatches) !== 1) {
    throw new Error(`The banlist entry matches ${String(state.bannedNameMatches)} catalog cards, expected 1, so the snapshot would hold an unresolved entry.`)
  }
  return needs
}

/** The host directory, relative to the repository, that the ingest files are copied into. */
export function hostImportDirectory() {
  return join(IMPORT_DIRECTORY, IMPORT_SUBDIRECTORY)
}

/** The `--file` value for one ingest file: relative to the import directory. */
export function importFileArgument(name) {
  return `${IMPORT_SUBDIRECTORY}/${name}`
}

/**
 * The arguments of one ingest mode run in the web container (`docker exec <web> dotnet
 * Grimoire.Server.dll <mode> …`): `rules-ingest` with the rules version and effective date,
 * or `banlist-ingest`.
 */
export function ingestArguments(mode) {
  switch (mode) {
    case 'rules-ingest':
      return ['rules-ingest', '--file', importFileArgument(RULES_FILE), ...RULES_ARGUMENTS]
    case 'banlist-ingest':
      return ['banlist-ingest', '--file', importFileArgument(BANLIST_FILE)]
    default:
      throw new Error(`Unknown ingest mode ${String(mode)}.`)
  }
}

/** What an ingest exit code means, from stack.mjs's usage. */
export function ingestOutcome(mode, status) {
  const meanings = { 0: 'stored', 1: 'failed provenance', 2: 'bad input or a duplicate', 3: 'unavailable' }
  return status === 0 ? null : `${mode} exited ${String(status)} (${meanings[status] ?? 'unexpected'})`
}

/**
 * Problems with the web container's mounts (`docker inspect … {{json .Mounts}}`): the
 * read-only import mount must come from `expectedSource`, the real path of this checkout's
 * host import directory, or the files the run copies would never reach the ingest modes.
 * `realpath` resolves the mount's source on the host; it answers its input when it cannot.
 */
export function importMountProblems(mounts, expectedSource, { realpath = (path) => path } = {}) {
  const found = (mounts ?? []).filter((mount) => mount?.Destination === IMPORT_MOUNT_PATH)
  if (found.length !== 1) {
    return [`the web container has ${String(found.length)} mounts at ${IMPORT_MOUNT_PATH}, expected 1`]
  }
  const problems = []
  if (realpath(String(found[0].Source)) !== expectedSource) {
    problems.push(`${IMPORT_MOUNT_PATH} comes from ${String(found[0].Source)}, not ${expectedSource}; start grimoire-validate from this checkout`)
  }
  if (found[0].RW !== false) {
    problems.push(`${IMPORT_MOUNT_PATH} is not read-only`)
  }
  return problems
}

/** The deck names of one fixture user: `<label> u<user> human`, then `opponent 1` to `3`. */
export function deckNames(label, user, count) {
  return Array.from({ length: count }, (_, index) => `${label} u${String(user)} ${index === 0 ? 'human' : `opponent ${String(index)}`}`)
}

/** The two requests that build one fixture deck after it is created, each answering its workspace. */
export function deckRequests(deckId, islandId, plan) {
  return [
    {
      method: 'POST',
      path: `${DECKS_PREFIX}/${deckId}/commanders`,
      body: JSON.stringify({ oracleCardId: COMMANDER_ID, catalogPrintId: null, role: 'commander' }),
      expectStatus: 200,
    },
    {
      method: 'PUT',
      path: `${DECKS_PREFIX}/${deckId}/entries`,
      body: JSON.stringify({ section: 'mainboard', oracleCardId: islandId, catalogPrintId: null, quantity: plan.fixture.mainboardIslands }),
      expectStatus: 200,
    },
  ]
}

/** `POST /app-api/decks` body for one fixture deck, empty until its commander and Islands are put. */
export function deckCreateBody(name) {
  return { name, format: DECK_FORMAT, notes: null, importText: null }
}

/** Problems with a built deck's workspace: the seed commander and the Islands, nothing else. */
export function deckProblems(workspace, islandId, plan) {
  const problems = []
  const commanders = workspace?.commanders ?? []
  if (commanders.length !== 1 || commanders[0]?.oracleCardId !== COMMANDER_ID) {
    problems.push(`commanders ${JSON.stringify(commanders.map((commander) => commander?.oracleCardId ?? null))}, expected [${COMMANDER_ID}]`)
  }
  const entries = workspace?.entries ?? []
  const islands = entries.filter((entry) => entry.section === 'mainboard' && entry.oracleCardId === islandId)
  if (entries.length !== 1 || islands.length !== 1 || islands[0].quantity !== plan.fixture.mainboardIslands) {
    problems.push(`entries ${JSON.stringify(entries.map((entry) => [entry.section, entry.quantity]))}, expected one mainboard Island entry of ${String(plan.fixture.mainboardIslands)}`)
  }
  return problems
}

/** Problems with a readiness report the fixture table must pass: ready, with no blocker. */
export function readinessProblems(report) {
  if (report?.ready === true) {
    return []
  }
  const codes = [...(report?.blockers ?? []), ...(report?.decks ?? []).flatMap((deck) => deck.blockers ?? [])].map((blocker) => blocker.code)
  return [`the table is not ready: ${codes.length === 0 ? 'no blocker reported' : [...new Set(codes)].join(', ')}`]
}
