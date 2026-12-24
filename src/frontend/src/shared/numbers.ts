const counts = new Intl.NumberFormat('en-US')

/** A count as a reader sees it, with a thousands separator: "11,718". */
export function formatCount(value: number): string {
  return counts.format(value)
}
