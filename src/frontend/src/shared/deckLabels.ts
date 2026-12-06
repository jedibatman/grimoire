// How a deck's format and update date read, on the deck pages and on the home page.

/** A format token's label: the token with its first letter capitalized ("Commander"). */
export function formatLabel(format: string): string {
  const words = format.replace(/_/gu, ' ')
  return words.charAt(0).toUpperCase() + words.slice(1)
}

const updatedFormat = new Intl.DateTimeFormat('en-US', { dateStyle: 'medium', timeZone: 'UTC' })

/** "Nov 21, 2026", in UTC so the label does not depend on the browser's zone. */
export function dateLabel(iso: string): string {
  const date = new Date(iso)
  return Number.isNaN(date.getTime()) ? '' : updatedFormat.format(date)
}
