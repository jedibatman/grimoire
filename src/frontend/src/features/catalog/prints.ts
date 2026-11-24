import type { CatalogGroupedPrints, CatalogPrint } from '@/api'

/**
 * Print choices the detail routes make from the grouped prints the server returns. The server
 * already orders families and special prints; these rules only pick among them.
 */

type KeyPart = number | string | bigint | readonly KeyPart[]

/** Compares two strings by code point, which is the byte order of their UTF-8 encodings. */
function compareStrings(left: string, right: string): number {
  const a = [...left]
  const b = [...right]
  for (let index = 0; index < Math.min(a.length, b.length); index += 1) {
    const difference = (a[index]?.codePointAt(0) ?? 0) - (b[index]?.codePointAt(0) ?? 0)
    if (difference !== 0) {
      return Math.sign(difference)
    }
  }
  return Math.sign(a.length - b.length)
}

/** Term order for the key parts used here: numbers before strings before lists. */
function compareParts(left: KeyPart, right: KeyPart): number {
  const rank = (part: KeyPart) => (typeof part === 'number' || typeof part === 'bigint' ? 0 : typeof part === 'string' ? 1 : 2)
  const difference = rank(left) - rank(right)
  if (difference !== 0) {
    return Math.sign(difference)
  }
  if (Array.isArray(left) && Array.isArray(right)) {
    for (let index = 0; index < Math.min(left.length, right.length); index += 1) {
      const result = compareParts(left[index] as KeyPart, right[index] as KeyPart)
      if (result !== 0) {
        return result
      }
    }
    return Math.sign(left.length - right.length)
  }
  if (typeof left === 'string' && typeof right === 'string') {
    return compareStrings(left, right)
  }
  const a = BigInt(left as number | bigint)
  const b = BigInt(right as number | bigint)
  return a < b ? -1 : a > b ? 1 : 0
}

/** Digit runs compare as whole numbers of any size and sort before text runs. */
function naturalKey(value: string): KeyPart[] {
  return (value.match(/\d+|\D+/gu) ?? []).map((token) => (/^\d+$/u.test(token) ? [0, BigInt(token)] : [1, token]))
}

function dayNumber(isoDate: string | null): number {
  if (isoDate === null) {
    return 0
  }
  const time = Date.parse(`${isoDate}T00:00:00Z`)
  return Number.isNaN(time) ? 0 : Math.floor(time / 86_400_000)
}

/** Today's UTC date as `YYYY-MM-DD`. */
export function utcToday(now: Date = new Date()): string {
  return now.toISOString().slice(0, 10)
}

/**
 * The print display order: ordinary before special, standard family first, released
 * before unreleased or undated, newest first, then standard root, set, natural collector
 * number, and identifier.
 */
function displayKey(print: CatalogPrint, today: string): KeyPart[] {
  const releasedAt = print.released_at
  return [
    print.is_special_print ? 1 : 0,
    print.is_standard_family_print ? 0 : 1,
    releasedAt === null || releasedAt > today ? 1 : 0,
    -dayNumber(releasedAt),
    print.standard_release_root_code ?? '',
    print.set_code,
    naturalKey(print.collector_number),
    print.id.toLowerCase(),
  ]
}

export function compareDisplayOrder(left: CatalogPrint, right: CatalogPrint, today: string): number {
  return compareParts(displayKey(left, today), displayKey(right, today))
}

/** The family a print belongs to: its variation root, else the print it varies, else itself. */
export function variationRootId(print: Pick<CatalogPrint, 'id' | 'variation_root_print_id' | 'variation_of_print_id'>): string {
  return print.variation_root_print_id ?? print.variation_of_print_id ?? print.id
}

/** Every print in the grouped response: families (base, then variations), then special prints. */
export function allPrints(grouped: CatalogGroupedPrints): CatalogPrint[] {
  return [
    ...grouped.print_families.flatMap((family) => [family.base_print, ...family.variations]),
    ...grouped.special_prints,
  ]
}

/**
 * The featured print with no print filters: the stored featured print among the family bases
 * and special prints, else the first family base, else the first special print.
 */
export function featuredPrint(grouped: CatalogGroupedPrints, featuredPrintId: string | null): CatalogPrint | null {
  const candidates = [...grouped.print_families.map((family) => family.base_print), ...grouped.special_prints]
  return (
    candidates.find((print) => print.id === featuredPrintId) ??
    grouped.print_families[0]?.base_print ??
    grouped.special_prints[0] ??
    null
  )
}

/**
 * The Oracle detail's print. With set or rarity filters, the first family representative among
 * the prints that satisfy both, so a refreshed detail keeps the print the search matched; with
 * none (or no match), the featured print.
 */
export function oracleDisplayPrint(
  grouped: CatalogGroupedPrints,
  featuredPrintId: string | null,
  filters: { sets: readonly string[]; rarities: readonly string[] },
  today: string = utcToday(),
): CatalogPrint | null {
  if (filters.sets.length === 0 && filters.rarities.length === 0) {
    return featuredPrint(grouped, featuredPrintId)
  }
  const sets = new Set(filters.sets.map((value) => value.toUpperCase()))
  const rarities = new Set(filters.rarities.map((value) => value.toLowerCase()))
  const candidates = allPrints(grouped)
    .filter(
      (print) =>
        (sets.size === 0 || sets.has(print.set_code.toUpperCase())) &&
        (rarities.size === 0 || rarities.has((print.rarity ?? '').toLowerCase())),
    )
    .sort((left, right) => compareDisplayOrder(left, right, today))

  const families = new Map<string, CatalogPrint[]>()
  for (const print of candidates) {
    const root = variationRootId(print)
    families.set(root, [...(families.get(root) ?? []), print])
  }
  const representatives = [...families.values()]
    .map((family) => family.find((print) => !print.is_variation) ?? family[0])
    .filter((print): print is CatalogPrint => print !== undefined)
    .sort((left, right) => compareDisplayOrder(left, right, today))

  return representatives[0] ?? featuredPrint(grouped, featuredPrintId)
}

/** How many prints each set has, so a repeated set shows collector numbers. */
export function setPrintCounts(grouped: CatalogGroupedPrints): ReadonlyMap<string, number> {
  const counts = new Map<string, number>()
  for (const print of allPrints(grouped)) {
    counts.set(print.set_code, (counts.get(print.set_code) ?? 0) + 1)
  }
  return counts
}

/** Every family print (bases and variations), leaving out special prints. */
function gameplayPrints(grouped: CatalogGroupedPrints): CatalogPrint[] {
  return grouped.print_families.flatMap((family) => [family.base_print, ...family.variations])
}

/** True when a family print (not a special print) is released, so legality applies. */
export function hasReleasedGameplayPrint(grouped: CatalogGroupedPrints): boolean {
  return gameplayPrints(grouped).some((print) => print.is_released)
}

/**
 * What the Legality region can show:
 * - `release-pending`: no family print is released, so legality does not apply yet;
 * - `refresh-pending`: the catalog data is dated on or before the card's first release (`firstRelease`),
 *   so its legality may still be the provider's pre-release placeholder;
 * - `current`: the stored legality applies, including when the catalog data date is unknown or no
 *   released family print carries a date.
 */
export type LegalityState =
  | { kind: 'release-pending' }
  | { kind: 'refresh-pending'; firstRelease: CatalogPrint & { released_at: string } }
  | { kind: 'current' }

/**
 * Compares the catalog data date (an ISO date-time, or null when unknown) with the earliest release
 * date among released family prints. The comparison is by UTC calendar date, and a card released on
 * the data date itself counts as possibly not caught up.
 */
export function legalityState(grouped: CatalogGroupedPrints, catalogDataAsOf: string | null): LegalityState {
  const released = gameplayPrints(grouped).filter((print) => print.is_released)
  if (released.length === 0) {
    return { kind: 'release-pending' }
  }
  const dataDate = catalogDataAsOf === null ? null : utcDate(catalogDataAsOf)
  if (dataDate === null) {
    return { kind: 'current' }
  }
  // A released print can arrive without a date; it cannot say when the card was first released.
  const firstRelease = released
    .filter((print): print is CatalogPrint & { released_at: string } => print.released_at !== null)
    .reduce<(CatalogPrint & { released_at: string }) | null>(
      (earliest, print) => (earliest === null || print.released_at < earliest.released_at ? print : earliest),
      null,
    )
  // ISO dates compare correctly as strings.
  return firstRelease !== null && dataDate <= firstRelease.released_at ? { kind: 'refresh-pending', firstRelease } : { kind: 'current' }
}

/** The UTC calendar date (`YYYY-MM-DD`) of an ISO date-time, or null when it does not parse. */
function utcDate(value: string): string | null {
  const time = Date.parse(value)
  return Number.isNaN(time) ? null : new Date(time).toISOString().slice(0, 10)
}
