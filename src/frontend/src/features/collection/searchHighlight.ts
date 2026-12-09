/** A run of a field's text, marked when it matches the search. */
export interface HighlightPart {
  readonly text: string
  readonly match: boolean
}

/**
 * Each code point lowered on its own by the locale-independent rule, or `null` when one lowers to
 * more than one code point, because then no position in the lowered text names one character.
 */
function lowerEach(text: string): string[] | null {
  const lowered: string[] = []
  for (const codePoint of text) {
    const lower = codePoint.toLowerCase()
    if ([...lower].length !== 1) {
      return null
    }
    lowered.push(lower)
  }
  return lowered
}

/**
 * Splits `text` into runs, marking each match of `query` (left to right, without overlap) with
 * both sides lowered per code point. Where lowering would change the length the text comes back
 * unmarked, so a mark never splits a character; the server still decides what matches. The runs
 * are plain text, for the view to escape.
 */
export function highlightParts(text: string, query: string): HighlightPart[] {
  if (text === '') {
    return []
  }
  const whole = [{ text, match: false }]
  const characters = [...text]
  const haystack = lowerEach(text)
  const needle = lowerEach(query)
  if (haystack === null || needle === null || needle.length === 0) {
    return whole
  }

  const parts: HighlightPart[] = []
  let plainStart = 0
  let index = 0
  while (index + needle.length <= haystack.length) {
    if (needle.every((codePoint, offset) => haystack[index + offset] === codePoint)) {
      if (index > plainStart) {
        parts.push({ text: characters.slice(plainStart, index).join(''), match: false })
      }
      parts.push({ text: characters.slice(index, index + needle.length).join(''), match: true })
      index += needle.length
      plainStart = index
    } else {
      index += 1
    }
  }
  if (plainStart < characters.length) {
    parts.push({ text: characters.slice(plainStart).join(''), match: false })
  }
  return parts
}
