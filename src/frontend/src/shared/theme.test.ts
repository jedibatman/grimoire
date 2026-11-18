import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { installTheme, readStoredPreference, setThemePreference, themePreference, themeStorageKey } from './theme'
import { themeBootAssetName, themeBootSource } from './themeBoot'

/** A controllable `prefers-color-scheme: dark` media query. */
function stubColorScheme(initiallyDark: boolean) {
  let dark = initiallyDark
  const listeners = new Set<() => void>()
  const media = {
    get matches() {
      return dark
    },
    media: '(prefers-color-scheme: dark)',
    addEventListener: (_type: string, listener: () => void) => listeners.add(listener),
    removeEventListener: (_type: string, listener: () => void) => listeners.delete(listener),
  }
  vi.stubGlobal(
    'matchMedia',
    vi.fn(() => media),
  )
  return {
    set(next: boolean) {
      dark = next
      listeners.forEach((listener) => listener())
    },
    listenerCount: () => listeners.size,
  }
}

function rootTheme() {
  const root = document.documentElement
  return { theme: root.getAttribute('data-theme'), preference: root.getAttribute('data-theme-preference') }
}

let uninstall: (() => void) | null = null

beforeEach(() => {
  localStorage.clear()
  document.documentElement.removeAttribute('data-theme')
  document.documentElement.removeAttribute('data-theme-preference')
})
afterEach(() => {
  uninstall?.()
  uninstall = null
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('theme preference', () => {
  it('follows the operating system in system mode, including later changes', () => {
    const scheme = stubColorScheme(true)
    uninstall = installTheme()

    expect(rootTheme()).toEqual({ theme: 'dark', preference: 'system' })
    expect(themePreference.value).toBe('system')

    scheme.set(false)
    expect(rootTheme()).toEqual({ theme: 'light', preference: 'system' })
  })

  it('stores light and dark under one key, removes it for system, and overrides the system scheme', () => {
    const scheme = stubColorScheme(true)
    uninstall = installTheme()

    setThemePreference('light')
    expect(localStorage.getItem(themeStorageKey)).toBe('light')
    expect(rootTheme()).toEqual({ theme: 'light', preference: 'light' })
    scheme.set(true)
    expect(rootTheme().theme).toBe('light')

    setThemePreference('dark')
    expect(localStorage.getItem(themeStorageKey)).toBe('dark')
    expect(rootTheme()).toEqual({ theme: 'dark', preference: 'dark' })

    setThemePreference('system')
    expect(localStorage.getItem(themeStorageKey)).toBeNull()
    expect(localStorage.length).toBe(0)
    expect(rootTheme()).toEqual({ theme: 'dark', preference: 'system' })
  })

  it('reads anything but light or dark as system', () => {
    stubColorScheme(false)
    localStorage.setItem(themeStorageKey, 'sepia')
    expect(readStoredPreference()).toBe('system')
    localStorage.setItem(themeStorageKey, 'dark')
    expect(readStoredPreference()).toBe('dark')
  })

  it('applies a choice made in another tab', () => {
    stubColorScheme(false)
    uninstall = installTheme()

    localStorage.setItem(themeStorageKey, 'dark')
    window.dispatchEvent(new StorageEvent('storage', { key: themeStorageKey, newValue: 'dark' }))
    expect(rootTheme()).toEqual({ theme: 'dark', preference: 'dark' })

    localStorage.clear()
    window.dispatchEvent(new StorageEvent('storage', { key: null }))
    expect(rootTheme()).toEqual({ theme: 'light', preference: 'system' })
  })

  it('still applies the choice when storage is unavailable', () => {
    stubColorScheme(false)
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new DOMException('denied', 'SecurityError')
    })
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new DOMException('denied', 'SecurityError')
    })
    uninstall = installTheme()

    setThemePreference('dark')
    expect(rootTheme()).toEqual({ theme: 'dark', preference: 'dark' })
    expect(readStoredPreference()).toBe('system')
  })

  it('removes its listeners when uninstalled, and a reinstall does not stack them', () => {
    const scheme = stubColorScheme(false)
    installTheme()
    uninstall = installTheme()
    expect(scheme.listenerCount()).toBe(1)
    uninstall()
    uninstall = null
    expect(scheme.listenerCount()).toBe(0)
  })
})

describe('theme head script', () => {
  function runBootScript() {
    // The head script is a classic script; run its source the way the browser would.
    new Function(themeBootSource)()
  }

  it('is named for the hashed asset and reads the same storage key', () => {
    expect(themeBootAssetName).toBe('theme-boot.js')
    expect(themeBootSource).toContain(JSON.stringify(themeStorageKey))
    expect(themeBootSource).not.toMatch(/\bimport\b|\bexport\b/u)
  })

  it.each([
    ['light', true, 'light'],
    ['dark', false, 'dark'],
    [null, true, 'dark'],
    [null, false, 'light'],
    ['sepia', true, 'dark'],
  ] as const)('applies stored %s with a dark system of %s as %s', (stored, systemDark, expected) => {
    stubColorScheme(systemDark)
    if (stored !== null) {
      localStorage.setItem(themeStorageKey, stored)
    }

    runBootScript()

    expect(rootTheme()).toEqual({
      theme: expected,
      preference: stored === 'light' || stored === 'dark' ? stored : 'system',
    })
  })

  it('falls back to light when storage and media queries both throw', () => {
    vi.stubGlobal('matchMedia', () => {
      throw new Error('unsupported')
    })
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new DOMException('denied', 'SecurityError')
    })

    runBootScript()

    expect(rootTheme()).toEqual({ theme: 'light', preference: 'system' })
  })

  it('agrees with the app on the first apply', () => {
    stubColorScheme(true)
    localStorage.setItem(themeStorageKey, 'light')
    runBootScript()
    const before = rootTheme()

    uninstall = installTheme()

    expect(rootTheme()).toEqual(before)
  })
})
