import { render, screen } from '@testing-library/vue'
import { describe, expect, it } from 'vitest'
import { createMemoryHistory, createRouter } from 'vue-router'

import { BootstrapLanding } from './index'

describe('BootstrapLanding', () => {
  it('identifies the replacement workspace and links to the catalog probe', async () => {
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        { path: '/', component: BootstrapLanding },
        { path: '/catalog', component: { template: '<p />' } },
      ],
    })
    await router.push('/')
    render(BootstrapLanding, { global: { plugins: [router] } })

    expect(
      screen.getByRole('heading', {
        level: 1,
        name: 'Grimoire Rewrite Workspace',
      }),
    ).toBeTruthy()
    expect(screen.getByRole('status').textContent).toContain('separate from the frozen Phoenix')
    expect(
      screen.getByRole('link', { name: 'Open The Catalog Bootstrap Probe' }).getAttribute('href'),
    ).toBe('/catalog')
  })
})
