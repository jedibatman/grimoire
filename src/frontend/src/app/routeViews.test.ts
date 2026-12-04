import { describe, expect, it, vi } from 'vitest'
import { defineComponent } from 'vue'
import type { RouteRecordRaw } from 'vue-router'

import { loadCatalogListBanner, loadCatalogListContext, loadCatalogPrintAction } from '@/features/collection'

import appShellSource from './AppShell.vue?raw'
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

  it('lists, by default, exactly the loaders the shell passes to defineAsyncComponent', () => {
    expect(shellSlotLoaders).toEqual([loadCatalogListContext, loadCatalogListBanner, loadCatalogPrintAction])
    const shellLoaders = [...appShellSource.matchAll(/defineAsyncComponent\((\w+)\)/gu)].map((match) => match[1])
    expect(shellLoaders).toEqual(shellSlotLoaders.map((load) => load.name))
    // A slot written with an inline loader or an options object would slip past the match above.
    // A comment in the shell that names `defineAsyncComponent(` also fails this, which is safe.
    expect(appShellSource.split('defineAsyncComponent(').length - 1).toBe(shellLoaders.length)
  })
})
