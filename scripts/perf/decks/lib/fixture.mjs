// The deck performance fixture: the card-name query, the deck lists built from its result, and
// the checks that the decks the client creates match the plan. Pure; unit-tested in
// ../decks-perf.test.mjs.
//
// Every list is Commander-shaped: a `Commander` header, one commander line, a `Deck` header,
// then one `1 <name>` line per card, joined by `\n` with no trailing newline. An N-line list
// therefore holds exactly N lines (the parser counts lines after newline normalization, and
// its limit is 1,000): one commander and N - 3 mainboard cards.
//
// From the query's commanders c0..c2 and name-ordered cards:
//   workspace  c0 + cards[0, W)              the workspace and entry-change decks (W entries)
//   shortA     c1 + cards[W, W + S)          the apply deck's starting list, and the short preview
//   shortB     c2 + cards[W + S, W + 2S)     the list the apply workload alternates with shortA
//   long       c0 + cards[0, L)              the long preview
// where W is `workspaceEntries`, S is `shortListLines - 3`, and L is `longListLines - 3`.
import { readFileSync } from 'node:fs'
import { join } from 'node:path'

import { DECKS_PERF_DIRECTORY } from './plan.mjs'

export const HEADER_LINES = 3
export const COMMANDERS_NEEDED = 3
export const DECK_FORMAT = 'commander'

/** A name the card-line pattern reads back unchanged and the CSV sniff never sees as a header. */
export const SAFE_NAME = /^[A-Za-z][A-Za-z0-9',-]*(?: [A-Za-z0-9',-]+)*$/u

export function isSafeName(name) {
  return typeof name === 'string' && SAFE_NAME.test(name) && !/^[Xx] /u.test(name)
}

/** Commander and card counts the fixture query must return for `fixture`. */
export function namesNeeded(fixture) {
  const short = fixture.shortListLines - HEADER_LINES
  const long = fixture.longListLines - HEADER_LINES
  if (!(Number.isInteger(fixture.workspaceEntries) && fixture.workspaceEntries > 0 && short > 0 && long > 0)) {
    throw new Error('The fixture needs positive workspaceEntries and lists longer than their three header lines.')
  }
  if (fixture.longListLines > 1000) {
    throw new Error('longListLines is over the parser limit of 1,000 lines.')
  }
  return { commanders: COMMANDERS_NEEDED, cards: Math.max(fixture.workspaceEntries + 2 * short, long) }
}

/** The read-only fixture query with its limits filled in. */
export function fixtureQuery(fixture, sql = readFileSync(join(DECKS_PERF_DIRECTORY, 'fixture.sql'), 'utf8')) {
  const needed = namesNeeded(fixture)
  return sql.replaceAll(':commander_limit', String(needed.commanders)).replaceAll(':card_limit', String(needed.cards))
}

/** The query's single JSON line, checked: enough distinct, safe names, commanders apart from cards. */
export function parseNames(output, fixture) {
  const lines = String(output)
    .split('\n')
    .filter((line) => line.trim() !== '')
  if (lines.length !== 1) {
    throw new Error(`The fixture query printed ${String(lines.length)} lines, expected 1.`)
  }
  const { commanders, cards } = JSON.parse(lines[0])
  const needed = namesNeeded(fixture)
  if (!Array.isArray(commanders) || commanders.length < needed.commanders) {
    throw new Error(`The catalog offers ${String(commanders?.length ?? 0)} commanders, the fixture needs ${String(needed.commanders)}.`)
  }
  if (!Array.isArray(cards) || cards.length < needed.cards) {
    throw new Error(`The catalog offers ${String(cards?.length ?? 0)} cards, the fixture needs ${String(needed.cards)}.`)
  }
  const all = [...commanders, ...cards]
  const unsafe = all.filter((name) => !isSafeName(name))
  if (unsafe.length > 0) {
    throw new Error(`The fixture query returned names the parser would not read back: ${unsafe.slice(0, 5).map((name) => JSON.stringify(name)).join(', ')}.`)
  }
  if (new Set(all.map((name) => name.toLowerCase())).size !== all.length) {
    throw new Error('The fixture query returned a name twice.')
  }
  return { commanders, cards }
}

/** One Commander-shaped list: the header lines, the commander, then one line per card. */
export function deckListText(commander, cards) {
  for (const name of [commander, ...cards]) {
    if (!isSafeName(name)) {
      throw new Error(`${JSON.stringify(name)} is not a fixture-safe card name.`)
    }
  }
  return ['Commander', `1 ${commander}`, 'Deck', ...cards.map((name) => `1 ${name}`)].join('\n')
}

/** Line count as the parser sees it: `\n`-separated, with a trailing newline adding an empty line. */
export function lineCount(text) {
  return text.split('\n').length
}

/**
 * Every list the workloads use, with the cards each one should resolve to:
 * `{ workspace, shortA, shortB, long }`, each `{ text, commander, cards, lines }`.
 */
export function buildLists(names, fixture) {
  const needed = namesNeeded(fixture)
  if (names.commanders.length < needed.commanders || names.cards.length < needed.cards) {
    throw new Error('Not enough names for the fixture.')
  }
  const workspaceEntries = fixture.workspaceEntries
  const short = fixture.shortListLines - HEADER_LINES
  const long = fixture.longListLines - HEADER_LINES
  const list = (commander, cards) => ({ commander, cards, text: deckListText(commander, cards), lines: HEADER_LINES + cards.length })
  const [c0, c1, c2] = names.commanders
  return {
    workspace: list(c0, names.cards.slice(0, workspaceEntries)),
    shortA: list(c1, names.cards.slice(workspaceEntries, workspaceEntries + short)),
    shortB: list(c2, names.cards.slice(workspaceEntries + short, workspaceEntries + 2 * short)),
    long: list(c0, names.cards.slice(0, long)),
  }
}

/** `POST /app-api/decks` bodies for the three fixture decks. */
export function fixtureDecks(lists, label) {
  const deck = (role, list) => ({ role, body: { name: `${label} ${role}`, format: DECK_FORMAT, notes: null, importText: list.text } })
  return [deck('workspace', lists.workspace), deck('entries', lists.workspace), deck('apply', lists.shortA)]
}

/** Problems with a created deck's workspace against the list it was created from. */
export function workspaceProblems(workspace, list) {
  const problems = []
  if (workspace?.catalogState !== 'available') {
    problems.push(`catalogState is ${String(workspace?.catalogState)}, expected available`)
  }
  const entries = workspace?.entries ?? []
  if (entries.length !== list.cards.length) {
    problems.push(`${String(entries.length)} entries, expected ${String(list.cards.length)}`)
  }
  if (entries.some((entry) => entry.section !== 'mainboard' || entry.quantity !== 1)) {
    problems.push('an entry is not one mainboard copy')
  }
  const commanders = workspace?.commanders ?? []
  if (commanders.length !== 1 || commanders[0]?.card?.name !== list.commander) {
    problems.push(`commanders ${JSON.stringify(commanders.map((commander) => commander?.card?.name ?? null))}, expected ${JSON.stringify([list.commander])}`)
  }
  if (typeof workspace?.deckFingerprint !== 'string' || workspace.deckFingerprint === '') {
    problems.push('no deckFingerprint')
  }
  return problems
}

/** Problems with a preview of `list`: it must be complete, with every card line resolved. */
export function previewProblems(preview, list) {
  const problems = []
  if (preview?.complete !== true) {
    problems.push('the preview is incomplete')
  }
  const rows = preview?.rows ?? []
  if (rows.length !== list.cards.length + 1) {
    problems.push(`${String(rows.length)} rows, expected ${String(list.cards.length + 1)}`)
  }
  const unresolved = rows.filter((row) => row.status !== 'resolved')
  if (unresolved.length > 0) {
    problems.push(`${String(unresolved.length)} rows not resolved, first ${JSON.stringify(unresolved.slice(0, 3).map((row) => `${row.name}: ${row.status}`))}`)
  }
  const errors = (preview?.issues ?? []).filter((issue) => issue.severity === 'error')
  if (errors.length > 0) {
    problems.push(`${String(errors.length)} error issues, first ${JSON.stringify(errors[0].code)}`)
  }
  for (const key of ['deckFingerprint', 'previewFingerprint']) {
    if (typeof preview?.[key] !== 'string' || preview[key] === '') {
      problems.push(`no ${key}`)
    }
  }
  return problems
}
