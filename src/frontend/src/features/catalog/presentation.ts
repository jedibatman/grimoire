import type { CatalogCardFace, CatalogOracleCardSummary, CatalogPricesDisplay, CatalogPrint } from '@/api'

/** A record with faces: an Oracle card or a print. The server always sends at least one face. */
interface WithFaces {
  card_faces: readonly CatalogCardFace[]
  image_uri: string | null
  thumbnail_uri: string | null
}

/** The face at `index`, falling back to the front face, as Phoenix does. */
export function faceAt<T extends WithFaces>(record: T, index: number): CatalogCardFace | null {
  return record.card_faces[index] ?? record.card_faces[0] ?? null
}

function faceImage(record: WithFaces | null, index: number): string | null {
  if (record === null) {
    return null
  }
  const face = faceAt(record, index)
  return face?.image_uri ?? face?.thumbnail_uri ?? null
}

function faceModalImage(record: WithFaces | null, index: number): string | null {
  if (record === null) {
    return null
  }
  const face = faceAt(record, index)
  return face?.modal_image_uri ?? face?.image_uri ?? face?.thumbnail_uri ?? null
}

/** The featured panel image: the print's face image or thumbnail, then the Oracle card's. */
export function featuredImage(print: WithFaces | null, card: WithFaces, faceIndex: number): string | null {
  return print === null ? faceModalImage(card, faceIndex) : (faceImage(print, faceIndex) ?? faceImage(card, faceIndex))
}

/** The enlarged image: each record's large image first, then its normal image and thumbnail. */
export function enlargedImage(print: WithFaces | null, card: WithFaces, faceIndex: number): string | null {
  return faceModalImage(print, faceIndex) ?? faceModalImage(card, faceIndex)
}

/** The record a search result presents: its display print when the server chose one. */
function resultRecord(card: CatalogOracleCardSummary): WithFaces & Pick<CatalogPrint, 'is_released' | 'released_at'> {
  return card.display_print ?? card
}

/** A result's preview image: the display print's (or card's) front image, then its thumbnail. */
export function resultImage(card: CatalogOracleCardSummary): string | null {
  const record = resultRecord(card)
  const face = faceAt(record, 0)
  return face === null ? (record.image_uri ?? record.thumbnail_uri) : (face.image_uri ?? face.thumbnail_uri)
}

/** A result's release badge, shown only when its record is not released: Preview with a date, else Pending. */
export function resultReleaseBadge(card: CatalogOracleCardSummary): string | null {
  const record = resultRecord(card)
  if (record.is_released) {
    return null
  }
  return record.released_at === null ? 'Pending' : 'Preview'
}

export interface ReleaseBadge {
  label: string
  tone: 'released' | 'mixed' | 'pending'
}

function displayDate(print: Pick<CatalogPrint, 'released_at_display'>): string {
  return print.released_at_display ?? '—'
}

/** The print detail badge: Released or Preview, with the print's date. */
export function printReleaseBadge(print: Pick<CatalogPrint, 'is_released' | 'released_at_display'>): ReleaseBadge {
  return print.is_released
    ? { label: `Released • ${displayDate(print)}`, tone: 'released' }
    : { label: `Preview • ${displayDate(print)}`, tone: 'pending' }
}

/** The Oracle detail badge in Phoenix's four variants. */
export function oracleReleaseBadge(
  featured: Pick<CatalogPrint, 'is_released' | 'released_at_display'> | null,
  releasedGameplayPrint: boolean,
): ReleaseBadge {
  if (releasedGameplayPrint && featured?.is_released) {
    return { label: `Released • ${displayDate(featured)}`, tone: 'released' }
  }
  if (releasedGameplayPrint) {
    return { label: 'Released card • preview print', tone: 'mixed' }
  }
  if (featured !== null) {
    return { label: `Preview • ${displayDate(featured)}`, tone: 'pending' }
  }
  return { label: 'Release pending', tone: 'pending' }
}

const priceLabels: ReadonlyArray<readonly [keyof CatalogPricesDisplay, string]> = [
  ['usd', 'USD'],
  ['usd_foil', 'USD foil'],
  ['usd_etched', 'USD etched'],
  ['eur', 'EUR'],
  ['eur_foil', 'EUR foil'],
]

/** The localized price rows the server chose, in a fixed order. */
export function priceRows(prices: CatalogPricesDisplay): { label: string; value: string }[] {
  return priceLabels.flatMap(([key, label]) => {
    const value = prices[key]
    return typeof value === 'string' && value !== '' ? [{ label, value }] : []
  })
}

const colorLabels: Readonly<Record<string, string>> = {
  W: 'White',
  U: 'Blue',
  B: 'Black',
  R: 'Red',
  G: 'Green',
  C: 'Colorless',
}

/** The six color-identity filter options, in Phoenix's order. */
export const colorOptions = ['W', 'U', 'B', 'R', 'G', 'C'] as const

export function colorLabel(code: string): string {
  return colorLabels[code] ?? code
}

/** `mythic_rare` reads as "Mythic rare", as Phoenix formats rarities. */
export function formatLabel(value: string): string {
  const spaced = value.replaceAll('_', ' ')
  return spaced.charAt(0).toUpperCase() + spaced.slice(1).toLowerCase()
}

/** A type filter value reads with a capital first letter. */
export function typeLabel(value: string): string {
  return value.charAt(0).toUpperCase() + value.slice(1).toLowerCase()
}

/** A print row's title: the set name, with the collector number when the set repeats. */
export function printRowTitle(print: Pick<CatalogPrint, 'set_name' | 'collector_number'>, showCollectorNumber: boolean): string {
  return showCollectorNumber ? `${print.set_name} #${print.collector_number}` : print.set_name
}

/**
 * The image hosts the shell's Content Security Policy allows (`img-src` in the server's
 * `TargetSpaHosting`). An image anywhere else would be blocked and show as broken.
 */
export const catalogImageHosts: ReadonlySet<string> = new Set(['cards.scryfall.io', 'svgs.scryfall.io'])

/**
 * Only absolute `https` references to an allowed image host are used as image sources; anything
 * else falls back to the "No image" state.
 */
export function safeHttpsUrl(raw: string | null | undefined): string | null {
  if (!raw) {
    return null
  }
  try {
    const url = new URL(raw)
    return url.protocol === 'https:' && url.port === '' && url.username === '' && url.password === '' && catalogImageHosts.has(url.hostname)
      ? raw
      : null
  } catch {
    return null
  }
}
