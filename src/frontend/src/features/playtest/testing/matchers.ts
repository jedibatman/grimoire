/**
 * The few DOM matchers the playtest suites read best with, written against plain DOM so the
 * project needs no extra test dependency. Imported for its side effect.
 */
import { expect } from 'vitest'

interface DomMatchers<R = unknown> {
  toBeInTheDocument: () => R
  toHaveTextContent: (text: string) => R
  toHaveFocus: () => R
  toBeDisabled: () => R
  toBeEnabled: () => R
  toBeChecked: () => R
  toHaveAttribute: (name: string, value?: string) => R
  toHaveAccessibleDescription: (text: string) => R
}

declare module 'vitest' {
  // eslint-disable-next-line @typescript-eslint/no-empty-object-type, @typescript-eslint/no-explicit-any -- module augmentation matching Vitest's own `Matchers<T = any>`
  interface Matchers<T = any> extends DomMatchers<T> {}
}

function element(received: unknown): Element {
  if (!(received instanceof Element)) {
    throw new TypeError('Expected a DOM element.')
  }
  return received
}

function isDisabled(target: Element): boolean {
  return (target as HTMLButtonElement).disabled === true || target.closest('fieldset:disabled') !== null
}

expect.extend({
  toBeInTheDocument(received: unknown) {
    const pass = received instanceof Element && received.isConnected
    return { pass, message: () => `expected the element ${pass ? 'not ' : ''}to be in the document` }
  },
  toHaveTextContent(received: unknown, text: string) {
    const content = (element(received).textContent ?? '').replace(/\s+/gu, ' ')
    const pass = content.includes(text)
    return { pass, message: () => `expected "${content}" ${pass ? 'not ' : ''}to contain "${text}"` }
  },
  toHaveFocus(received: unknown) {
    const pass = document.activeElement === element(received)
    return { pass, message: () => `expected the element ${pass ? 'not ' : ''}to have focus; focus is on ${document.activeElement?.outerHTML.slice(0, 120) ?? 'nothing'}` }
  },
  toBeDisabled(received: unknown) {
    const pass = isDisabled(element(received))
    return { pass, message: () => `expected the element ${pass ? 'not ' : ''}to be disabled` }
  },
  toBeEnabled(received: unknown) {
    const pass = !isDisabled(element(received))
    return { pass, message: () => `expected the element ${pass ? 'not ' : ''}to be enabled` }
  },
  toBeChecked(received: unknown) {
    const pass = (element(received) as HTMLInputElement).checked
    return { pass, message: () => `expected the element ${pass ? 'not ' : ''}to be checked` }
  },
  toHaveAttribute(received: unknown, name: string, value?: string) {
    const actual = element(received).getAttribute(name)
    const pass = actual !== null && (value === undefined || actual === value)
    return { pass, message: () => `expected attribute ${name}${value === undefined ? '' : `="${value}"`} ${pass ? 'not ' : ''}to be present; it is ${String(actual)}` }
  },
  toHaveAccessibleDescription(received: unknown, text: string) {
    const ids = (element(received).getAttribute('aria-describedby') ?? '').split(/\s+/u).filter(Boolean)
    const description = ids
      .map((id) => document.getElementById(id)?.textContent?.trim() ?? '')
      .join(' ')
      .trim()
    const pass = description === text
    return { pass, message: () => `expected the description "${description}" ${pass ? 'not ' : ''}to be "${text}"` }
  },
})
