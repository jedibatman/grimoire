import { readonly, ref } from 'vue'

import { themeStorageKey } from '@/shared/themeBoot'

/**
 * The browser-local theme preference. Light and dark are stored in Local Storage under one key;
 * system mode removes the key and follows the operating system. Nothing about the theme reaches
 * the server or the account.
 *
 * The theme head script (`src/shared/themeBoot.ts`) applies the stored choice before the app
 * bundle runs, so the first render already has the right palette. It reads the same key.
 */

export type ThemePreference = 'system' | 'light' | 'dark'
export type ResolvedTheme = 'light' | 'dark'

export { themeStorageKey }
export const themePreferences: readonly ThemePreference[] = ['system', 'light', 'dark']

const darkQuery = '(prefers-color-scheme: dark)'

/** The stored choice; anything but `light` or `dark`, or unreadable storage, means system. */
export function readStoredPreference(): ThemePreference {
  try {
    const value = window.localStorage.getItem(themeStorageKey)
    return value === 'light' || value === 'dark' ? value : 'system'
  } catch {
    return 'system'
  }
}

function systemTheme(): ResolvedTheme {
  try {
    return window.matchMedia(darkQuery).matches ? 'dark' : 'light'
  } catch {
    return 'light'
  }
}

export function resolveTheme(preference: ThemePreference): ResolvedTheme {
  return preference === 'system' ? systemTheme() : preference
}

const preference = ref<ThemePreference>('system')

/** The current preference, for the theme control. */
export const themePreference = readonly(preference)

function apply(): void {
  const root = document.documentElement
  root.setAttribute('data-theme', resolveTheme(preference.value))
  root.setAttribute('data-theme-preference', preference.value)
}

/** Stores (or, for system, removes) the choice and applies it at once. */
export function setThemePreference(next: ThemePreference): void {
  try {
    if (next === 'system') {
      window.localStorage.removeItem(themeStorageKey)
    } else {
      window.localStorage.setItem(themeStorageKey, next)
    }
  } catch {
    // Storage may be unavailable; the choice still applies to this page.
  }
  preference.value = next
  apply()
}

let installed: (() => void) | null = null

/**
 * Reads the stored choice, applies it, and keeps it current: system mode follows the operating
 * system's color scheme, and a choice made in another tab arrives through the `storage` event.
 * Returns the uninstall function.
 */
export function installTheme(): () => void {
  installed?.()
  preference.value = readStoredPreference()
  apply()

  const onStorage = (event: StorageEvent) => {
    if (event.key === themeStorageKey || event.key === null) {
      preference.value = readStoredPreference()
      apply()
    }
  }
  const onSchemeChange = () => {
    if (preference.value === 'system') {
      apply()
    }
  }
  let media: MediaQueryList | null = null
  try {
    media = window.matchMedia(darkQuery)
  } catch {
    media = null
  }
  window.addEventListener('storage', onStorage)
  media?.addEventListener('change', onSchemeChange)

  installed = () => {
    window.removeEventListener('storage', onStorage)
    media?.removeEventListener('change', onSchemeChange)
    installed = null
  }
  return installed
}
