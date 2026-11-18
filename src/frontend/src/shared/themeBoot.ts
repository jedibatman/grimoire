/**
 * The theme head script. The Vite theme plugin (`vite.config.ts`) emits this source as the
 * hashed `theme-boot.js` asset and links it at the top of the shell's `<head>`, ahead of the
 * stylesheet and the module entry, so the stored palette applies before the first paint. It is a
 * classic script with no imports; `src/shared/theme.ts` takes over once the app runs.
 *
 * This module holds only plain data, so the Node-side Vite config can import it.
 */

/** The Local Storage key for the browser-local theme choice: `light`, `dark`, or absent. */
export const themeStorageKey = 'grimoire:theme'

/** The emitted asset's name; Vite adds the content hash. */
export const themeBootAssetName = 'theme-boot.js'

export const themeBootSource = `(function () {
  var preference = 'system';
  try {
    var stored = window.localStorage.getItem(${JSON.stringify(themeStorageKey)});
    if (stored === 'light' || stored === 'dark') {
      preference = stored;
    }
  } catch (error) {
    preference = 'system';
  }
  var resolved = preference;
  if (preference === 'system') {
    try {
      resolved = window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
    } catch (error) {
      resolved = 'light';
    }
  }
  var root = document.documentElement;
  root.setAttribute('data-theme', resolved);
  root.setAttribute('data-theme-preference', preference);
})();
`
