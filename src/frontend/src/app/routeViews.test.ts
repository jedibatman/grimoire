import { describe, expect, it, vi } from 'vitest'
import { defineComponent } from 'vue'
import type { RouteRecordRaw } from 'vue-router'

import { loadRouteViews } from './routeViews'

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
