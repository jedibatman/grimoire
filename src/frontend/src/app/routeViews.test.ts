import { describe, expect, it, vi } from 'vitest'
import { defineComponent } from 'vue'
import type { RouteRecordRaw } from 'vue-router'

import { loadCatalogListBanner, loadCatalogListContext, loadCatalogPrintAction } from '@/features/collection'
import { featureExtensionSlots } from '@/shared/featureManifest'

import appShellSource from './AppShell.vue?raw'
import { extensionLoaders } from './features'
import { loadRouteViews, loadShellSlots, shellSlotLoaders } from './routeViews'

const view = defineComponent({ template: '<h1>View</h1>' })

describe('loadRouteViews', () => {
  it('awaits the loader of each named route', async () => {
    let release = () => {}
    const held = new Promise<void>((resolve) => {
      release = resolve
    })
    const load = vi.fn(async () => {
      await held
      return { default: view }
    })
    const routes: RouteRecordRaw[] = [{ path: '/a', name: 'a', component: load }]

    let settled = false
    const loading = loadRouteViews(['a'], routes).then(() => {
      settled = true
    })
    await new Promise((resolve) => setTimeout(resolve, 0))
    expect(load).toHaveBeenCalledOnce()
    expect(settled).toBe(false)

    release()
    await loading
    expect(settled).toBe(true)
  })

  it('rejects a route name no record declares, naming it', async () => {
    await expect(loadRouteViews(['missing'], [])).rejects.toThrow('Unknown route missing.')
  })

  it('rejects a route without a lazy loader, naming it', async () => {
    const routes: RouteRecordRaw[] = [{ path: '/b', name: 'b', component: view }]
    await expect(loadRouteViews(['b'], routes)).rejects.toThrow('Route b has no lazy component loader.')
  })

  it('loads the real feature routes by default', async () => {
    await expect(loadRouteViews(['home'])).resolves.toBeUndefined()
  })
})

describe('loadShellSlots', () => {
  it('awaits every loader it is given', async () => {
    let release = () => {}
    const held = new Promise<void>((resolve) => {
      release = resolve
    })
    const first = vi.fn(async () => view)
    const second = vi.fn(async () => {
      await held
      return view
    })

    let settled = false
    const loading = loadShellSlots([first, second]).then(() => {
      settled = true
    })
    await new Promise((resolve) => setTimeout(resolve, 0))
    expect(first).toHaveBeenCalledOnce()
    expect(second).toHaveBeenCalledOnce()
    expect(settled).toBe(false)

    release()
    await loading
    expect(settled).toBe(true)
  })

  it('rejects when a loader rejects', async () => {
    await expect(
      loadShellSlots([
        async () => {
          throw new Error('Slot failed.')
        },
      ]),
    ).rejects.toThrow('Slot failed.')
  })

  it('lists, by default, the shell\'s named loaders and then every extension loader, slot by slot', () => {
    const named = [loadCatalogListContext, loadCatalogListBanner, loadCatalogPrintAction]
    expect(shellSlotLoaders).toEqual([...named, ...featureExtensionSlots.flatMap((slot) => extensionLoaders[slot])])

    // The named slots: one call per loader, by name.
    const shellLoaders = [...appShellSource.matchAll(/defineAsyncComponent\((\w+)\)/gu)]
      .map((match) => match[1])
      .filter((name) => name !== 'load')
    expect(shellLoaders).toEqual(named.map((load) => load.name))
    // The extension slots: each provided under its own key, wrapping that slot's loaders and no other.
    const extensionSlots = [
      ...appShellSource.matchAll(
        /provide\(\s*(\w+),\s*extensionLoaders\.(\w+)\.map\(\(load\) => defineAsyncComponent\(load\)\),?\s*\)/gu,
      ),
    ].map((match) => [match[1], match[2]])
    expect(extensionSlots).toEqual(featureExtensionSlots.map((slot) => [`${slot}SlotKey`, slot]))
    // A slot written with an inline loader or an options object would slip past both matches above.
    // A comment in the shell that names `defineAsyncComponent(` also fails this, which is safe.
    expect(appShellSource.split('defineAsyncComponent(').length - 1).toBe(shellLoaders.length + featureExtensionSlots.length)
  })
})
