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
